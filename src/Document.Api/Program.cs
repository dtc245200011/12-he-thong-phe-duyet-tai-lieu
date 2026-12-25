using Document.Api.Dtos;
using Document.Api.Models;
using Document.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Document.Api.GraphQL;
using ApprovalPolicy.Grpc;
using Grpc.Core;
using Grpc.Net.Client;
using Document.Api.Messaging;
using Document.Contracts;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddSingleton<ConnectionTracker>();
builder.Services.AddSingleton<RabbitMqNotificationPublisher>();

var policyGrpcUrl = builder.Configuration["GrpcServices:ApprovalPolicyUrl"] ?? "http://localhost:5200";
builder.Services.AddSingleton(_ =>
{
    var channel = GrpcChannel.ForAddress(policyGrpcUrl);
    return new PolicyValidator.PolicyValidatorClient(channel);
});

var app = builder.Build();
app.MapHub<DocumentHub>("/hubs/documents");

var documents = new List<DocumentEntity>();

app.MapGet("/", () => Results.Ok(new
{
    service = "Document.Api",
    version = "2.0-restful",
    status = "running"
}));

// 1. POST /documents - Tạo tài liệu mới
app.MapPost("/documents", async (CreateDocumentRequest request, RabbitMqNotificationPublisher publisher, CancellationToken cancellationToken) =>
{
    if (string.IsNullOrWhiteSpace(request.Title) ||
        string.IsNullOrWhiteSpace(request.CreatedBy) ||
        string.IsNullOrWhiteSpace(request.Approver))
    {
        return Results.BadRequest(new ApiError(
            "INVALID_DOCUMENT",
            "Tieu de, nguoi tao va nguoi phe duyet khong duoc de trong."));
    }

    var entity = new DocumentEntity
    {
        Title = request.Title.Trim(),
        Content = request.Content?.Trim() ?? string.Empty,
        CreatedBy = request.CreatedBy.Trim(),
        Approver = request.Approver.Trim(),
        Status = "Draft"
    };

    entity.History.Add(new ApprovalHistoryEntity(
        Id: Guid.NewGuid(),
        Action: "Created",
        FromStatus: "None",
        ToStatus: "Draft",
        PerformedBy: entity.CreatedBy,
        Comment: "Khoi tao tai lieu nhap",
        Timestamp: entity.CreatedAt
    ));

    await publisher.PublishAsync(
    DocumentRoutingKeys.Created,
    new DocumentEvent(
        EventId: $"EVT-{Guid.NewGuid():N}",
        EventType: DocumentRoutingKeys.Created,
        DocumentId: entity.Id,
        Title: entity.Title,
        NewStatus: entity.Status,
        PerformedBy: entity.CreatedBy,
        Recipient: entity.CreatedBy,
        Message: $"Tai lieu '{entity.Title}' vua duoc khoi tao o trang thai Draft.",
        Version: "1.0",
        Timestamp: entity.CreatedAt
    ),
    cancellationToken);

    documents.Add(entity);

    return Results.Created($"/documents/{entity.Id}", MapToDetailDto(entity));
});

// 2. GET /documents?status=...&approver=... - Tra cứu danh sách có lọc
app.MapGet("/documents", (string? status, string? approver) =>
{
    IEnumerable<DocumentEntity> query = documents;

    if (!string.IsNullOrWhiteSpace(status))
    {
        query = query.Where(d => d.Status.Equals(status.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    if (!string.IsNullOrWhiteSpace(approver))
    {
        query = query.Where(d => d.Approver.Equals(approver.Trim(), StringComparison.OrdinalIgnoreCase));
    }

    var result = query
        .OrderByDescending(d => d.UpdatedAt)
        .Select(MapToSummaryDto)
        .ToList();

    return Results.Ok(result);
});

// 3. GET /documents/{id} - Xem chi tiết tài liệu kèm lịch sử xử lý
app.MapGet("/documents/{id:guid}", (Guid id) =>
{
    var entity = documents.FirstOrDefault(d => d.Id == id);
    return entity is null
        ? Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Khong tim thay tai lieu voi ma {id}."))
        : Results.Ok(MapToDetailDto(entity));
});

// 4. POST /documents/{id}/submit-with-notification - Gửi tài liệu phê duyệt và đẩy thông báo real-time
app.MapPost("/documents/{id:guid}/submit", async (
    Guid id,
    IHubContext<DocumentHub> hubContext,
    PolicyValidator.PolicyValidatorClient policyClient, RabbitMqNotificationPublisher publisher,
    CancellationToken cancellationToken) =>
{
    var entity = documents.FirstOrDefault(d => d.Id == id);
    if (entity is null)
    {
        return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Khong tim thay tai lieu voi ma {id}."));
    }

    if (entity.Status != "Draft")
    {
        return Results.Conflict(new ApiError(
            "INVALID_STATE_TRANSITION",
            $"Chi co the gui duyet tai lieu o trang thai Draft. Trang thai hien tai: {entity.Status}."));
    }

    // Gọi dịch vụ nội bộ ApprovalPolicy.GrpcService qua gRPC (HTTP/2)
    try
    {
        var grpcRequest = new ValidateDocumentRequest
        {
            DocumentId = entity.Id.ToString(),
            Title = entity.Title,
            Content = entity.Content,
            CreatedBy = entity.CreatedBy,
            Approver = entity.Approver
        };

        var reply = await policyClient.ValidateForSubmissionAsync(
            grpcRequest,
            deadline: DateTime.UtcNow.AddSeconds(3),
            cancellationToken: cancellationToken);

        if (!reply.IsValid)
        {
            return Results.BadRequest(new ApiError("POLICY_REJECTED", reply.Message));
        }
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.InvalidArgument)
    {
        return Results.BadRequest(new ApiError("POLICY_VIOLATION", ex.Status.Detail));
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.DeadlineExceeded)
    {
        return Results.Json(
            new ApiError("POLICY_TIMEOUT", "Dich vu kiem tra chinh sach (gRPC) phan hoi qua thoi han."),
            statusCode: StatusCodes.Status504GatewayTimeout);
    }
    catch (RpcException ex) when (ex.StatusCode == StatusCode.Cancelled)
    {
        return Results.BadRequest(new ApiError("POLICY_CANCELLED", "Yeu cau kiem tra chinh sach da bi huy."));
    }
    catch (RpcException ex)
    {
        return Results.Json(
            new ApiError("POLICY_SERVICE_UNAVAILABLE", $"Khong the ket noi toi ApprovalPolicy.GrpcService ({ex.StatusCode}): {ex.Status.Detail}"),
            statusCode: StatusCodes.Status503ServiceUnavailable);
    }

    // Chỉ chuyển trạng thái và bắn thông báo SignalR khi gRPC xác nhận hợp lệ
    var now = DateTimeOffset.UtcNow;
    entity.Status = "Submitted";
    entity.UpdatedAt = now;
    entity.History.Add(new ApprovalHistoryEntity(
        Guid.NewGuid(), "Submitted", "Draft", "Submitted",
        entity.CreatedBy, "Da vuot qua kiem tra chinh sach gRPC va gui duyet", now));

    var notification = new DocumentNotificationDto(
        entity.Id, entity.Title, "DocumentSubmitted", entity.Status,
        entity.CreatedBy, $"Ban co tai lieu moi can phe duyet tu {entity.CreatedBy}.", now);


    await hubContext.Clients
        .Group(DocumentHub.GetUserGroup(entity.Approver))
        .SendAsync("DocumentNotification", notification, cancellationToken);

    await publisher.PublishAsync(
    DocumentRoutingKeys.Submitted,
    new DocumentEvent(
        EventId: $"EVT-{Guid.NewGuid():N}",
        EventType: DocumentRoutingKeys.Submitted,
        DocumentId: entity.Id,
        Title: entity.Title,
        NewStatus: entity.Status,
        PerformedBy: entity.CreatedBy,
        Recipient: entity.Approver,
        Message: $"Ban co tai lieu moi '{entity.Title}' can phe duyet tu {entity.CreatedBy}.",
        Version: "1.0",
        Timestamp: now
    ),
    cancellationToken);

    return Results.Ok(MapToDetailDto(entity));
});


// 5. POST /documents/{id}/approve-with-notification - Phê duyệt tài liệu và đẩy thông báo real-time
app.MapPost("/documents/{id:guid}/approve", async (Guid id, ReviewDocumentRequest request, RabbitMqNotificationPublisher publisher, CancellationToken cancellationToken, IHubContext <DocumentHub> hubContext) =>
{
    var entity = documents.FirstOrDefault(d => d.Id == id);
    if (entity is null)
        return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Khong tim thay tai lieu voi ma {id}."));

    if (string.IsNullOrWhiteSpace(request.PerformedBy))
        return Results.BadRequest(new ApiError("INVALID_REVIEWER", "Thieu thong tin nguoi thuc hien phe duyet."));

    if (!entity.Approver.Equals(request.PerformedBy.Trim(), StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new ApiError("UNAUTHORIZED_APPROVER", $"Nguoi duyet duoc chi dinh la '{entity.Approver}'."));

    if (entity.Status != "Submitted")
        return Results.Conflict(new ApiError("INVALID_STATE_TRANSITION", $"Chi co the phe duyet tai lieu o trang thai Submitted."));

    var now = DateTimeOffset.UtcNow;
    entity.Status = "Approved";
    entity.UpdatedAt = now;
    var comment = request.Comment?.Trim() ?? "Dong y phe duyet";
    entity.History.Add(new ApprovalHistoryEntity(
        Guid.NewGuid(), "Approved", "Submitted", "Approved",
        request.PerformedBy.Trim(), comment, now));

    // Đẩy thông báo real-time về Người tạo (CreatedBy)
    var notification = new DocumentNotificationDto(
        entity.Id, entity.Title, "DocumentApproved", entity.Status,
        request.PerformedBy.Trim(), $"Tai lieu da duoc phe duyet. Ghi chu: {comment}", now);

    await hubContext.Clients
        .Group(DocumentHub.GetUserGroup(entity.CreatedBy))
        .SendAsync("DocumentNotification", notification);

    await publisher.PublishAsync(
    DocumentRoutingKeys.Approved,
    new DocumentEvent(
        EventId: $"EVT-{Guid.NewGuid():N}",
        EventType: DocumentRoutingKeys.Approved,
        DocumentId: entity.Id,
        Title: entity.Title,
        NewStatus: entity.Status,
        PerformedBy: request.PerformedBy.Trim(),
        Recipient: entity.CreatedBy,
        Message: $"Tai lieu '{entity.Title}' da duoc phe duyet. Ghi chu: {comment}",
        Version: "1.0",
        Timestamp: now
    ),
    cancellationToken);

    return Results.Ok(MapToDetailDto(entity));
});

// 6. POST /documents/{id}/reject-with-notification - Từ chối tài liệu và đẩy thông báo real-time
app.MapPost("/documents/{id:guid}/reject", async (Guid id, ReviewDocumentRequest request, RabbitMqNotificationPublisher publisher, CancellationToken cancellationToken, IHubContext <DocumentHub> hubContext) =>
{
    var entity = documents.FirstOrDefault(d => d.Id == id);
    if (entity is null)
        return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Khong tim thay tai lieu voi ma {id}."));

    if (string.IsNullOrWhiteSpace(request.PerformedBy) || string.IsNullOrWhiteSpace(request.Comment))
        return Results.BadRequest(new ApiError("INVALID_REJECTION", "Bat buoc nhap nguoi thuc hien va ly do tu choi."));

    if (!entity.Approver.Equals(request.PerformedBy.Trim(), StringComparison.OrdinalIgnoreCase))
        return Results.BadRequest(new ApiError("UNAUTHORIZED_APPROVER", $"Nguoi duyet duoc chi dinh la '{entity.Approver}'."));

    if (entity.Status != "Submitted")
        return Results.Conflict(new ApiError("INVALID_STATE_TRANSITION", $"Chi co the tu choi tai lieu o trang thai Submitted."));

    var now = DateTimeOffset.UtcNow;
    entity.Status = "Rejected";
    entity.UpdatedAt = now;
    var comment = request.Comment.Trim();
    entity.History.Add(new ApprovalHistoryEntity(
        Guid.NewGuid(), "Rejected", "Submitted", "Rejected",
        request.PerformedBy.Trim(), comment, now));

    // Đẩy thông báo real-time về Người tạo (CreatedBy)
    var notification = new DocumentNotificationDto(
        entity.Id, entity.Title, "DocumentRejected", entity.Status,
        request.PerformedBy.Trim(), $"Tai lieu bi tu choi. Ly do: {comment}", now);

    await hubContext.Clients
        .Group(DocumentHub.GetUserGroup(entity.CreatedBy))
        .SendAsync("DocumentNotification", notification);

    await publisher.PublishAsync(
    DocumentRoutingKeys.Rejected,
    new DocumentEvent(
        EventId: $"EVT-{Guid.NewGuid():N}",
        EventType: DocumentRoutingKeys.Rejected,
        DocumentId: entity.Id,
        Title: entity.Title,
        NewStatus: entity.Status,
        PerformedBy: request.PerformedBy.Trim(),
        Recipient: entity.CreatedBy,
        Message: $"Tai lieu '{entity.Title}' bi tu choi. Ly do: {comment}",
        Version: "1.0",
        Timestamp: now
    ),
    cancellationToken);

    return Results.Ok(MapToDetailDto(entity));
});

// 7. POST /graphql - Truy vấn linh hoạt danh sách tài liệu theo trường yêu cầu
app.MapPost("/graphql", (GraphqlRequest? request) =>
{
    var result = DocumentGraphqlEngine.ExecuteQuery(request?.Query, documents);

    // Trả 400 BadRequest khi truy vấn lỗi và 200 OK khi hợp lệ (theo quy ước bài thực hành Chương 4)
    return result.HasErrors
        ? Results.BadRequest(result)
        : Results.Ok(result);
});

app.MapGet("/connections", (ConnectionTracker tracker) => Results.Ok(new
{
    activeConnections = tracker.ActiveCount,
    clients = tracker.GetActiveConnections()
}));

app.Run();


static DocumentSummaryDto MapToSummaryDto(DocumentEntity d) =>
    new(d.Id, d.Title, d.CreatedBy, d.Approver, d.Status, d.CreatedAt, d.UpdatedAt);

static DocumentDetailDto MapToDetailDto(DocumentEntity d) =>
    new(
        d.Id,
        d.Title,
        d.Content,
        d.CreatedBy,
        d.Approver,
        d.Status,
        d.CreatedAt,
        d.UpdatedAt,
        d.History.Select(h => new ApprovalHistoryDto(
            h.Action, h.FromStatus, h.ToStatus, h.PerformedBy, h.Comment, h.Timestamp)).ToList()
    );