using Document.Api.Dtos;
using Document.Api.Models;
using Document.Api.Hubs;
using Microsoft.AspNetCore.SignalR;
using Document.Api.GraphQL;

var builder = WebApplication.CreateBuilder(args);
builder.Services.AddSignalR();
builder.Services.AddSingleton<ConnectionTracker>();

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
app.MapPost("/documents", (CreateDocumentRequest request) =>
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
app.MapPost("/documents/{id:guid}/submit", async (Guid id, IHubContext<DocumentHub> hubContext) =>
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

    var now = DateTimeOffset.UtcNow;
    entity.Status = "Submitted";
    entity.UpdatedAt = now;
    entity.History.Add(new ApprovalHistoryEntity(
        Guid.NewGuid(), "Submitted", "Draft", "Submitted",
        entity.CreatedBy, "Gui tai lieu vao quy trinh phe duyet", now));

    // Đẩy thông báo real-time tới Người phê duyệt (Approver)
    var notification = new DocumentNotificationDto(
        entity.Id, entity.Title, "DocumentSubmitted", entity.Status,
        entity.CreatedBy, $"Ban co tai lieu moi can phe duyet tu {entity.CreatedBy}.", now);

    await hubContext.Clients
        .Group(DocumentHub.GetUserGroup(entity.Approver))
        .SendAsync("DocumentNotification", notification);

    return Results.Ok(MapToDetailDto(entity));
});


// 5. POST /documents/{id}/approve-with-notification - Phê duyệt tài liệu và đẩy thông báo real-time
app.MapPost("/documents/{id:guid}/approve", async (Guid id, ReviewDocumentRequest request, IHubContext<DocumentHub> hubContext) =>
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

    return Results.Ok(MapToDetailDto(entity));
});

// 6. POST /documents/{id}/reject-with-notification - Từ chối tài liệu và đẩy thông báo real-time
app.MapPost("/documents/{id:guid}/reject", async (Guid id, ReviewDocumentRequest request, IHubContext<DocumentHub> hubContext) =>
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