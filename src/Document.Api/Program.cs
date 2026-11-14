using Document.Api.Dtos;
using Document.Api.Models;

var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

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

// 4. POST /documents/{id}/submit - Gửi tài liệu phê duyệt (Draft -> Submitted)
app.MapPost("/documents/{id:guid}/submit", (Guid id) =>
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
        Id: Guid.NewGuid(),
        Action: "Submitted",
        FromStatus: "Draft",
        ToStatus: "Submitted",
        PerformedBy: entity.CreatedBy,
        Comment: "Gui tai lieu vao quy trinh phe duyet",
        Timestamp: now
    ));

    return Results.Ok(MapToDetailDto(entity));
});

// 5. POST /documents/{id}/approve - Phê duyệt tài liệu (Submitted -> Approved)
app.MapPost("/documents/{id:guid}/approve", (Guid id, ReviewDocumentRequest request) =>
{
    var entity = documents.FirstOrDefault(d => d.Id == id);
    if (entity is null)
    {
        return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Khong tim thay tai lieu voi ma {id}."));
    }

    if (string.IsNullOrWhiteSpace(request.PerformedBy))
    {
        return Results.BadRequest(new ApiError("INVALID_REVIEWER", "Thieu thong tin nguoi thuc hien phe duyet."));
    }

    if (!entity.Approver.Equals(request.PerformedBy.Trim(), StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest(new ApiError(
            "UNAUTHORIZED_APPROVER",
            $"Nguoi duyet duoc chi dinh la '{entity.Approver}', khong phai '{request.PerformedBy}'."));
    }

    if (entity.Status != "Submitted")
    {
        return Results.Conflict(new ApiError(
            "INVALID_STATE_TRANSITION",
            $"Chi co the phe duyet tai lieu o trang thai Submitted. Trang thai hien tai: {entity.Status}."));
    }

    var now = DateTimeOffset.UtcNow;
    entity.Status = "Approved";
    entity.UpdatedAt = now;
    entity.History.Add(new ApprovalHistoryEntity(
        Id: Guid.NewGuid(),
        Action: "Approved",
        FromStatus: "Submitted",
        ToStatus: "Approved",
        PerformedBy: request.PerformedBy.Trim(),
        Comment: request.Comment?.Trim() ?? "Dong y phe duyet",
        Timestamp: now
    ));

    return Results.Ok(MapToDetailDto(entity));
});

// 6. POST /documents/{id}/reject - Từ chối tài liệu (Submitted -> Rejected)
app.MapPost("/documents/{id:guid}/reject", (Guid id, ReviewDocumentRequest request) =>
{
    var entity = documents.FirstOrDefault(d => d.Id == id);
    if (entity is null)
    {
        return Results.NotFound(new ApiError("DOCUMENT_NOT_FOUND", $"Khong tim thay tai lieu voi ma {id}."));
    }

    if (string.IsNullOrWhiteSpace(request.PerformedBy) || string.IsNullOrWhiteSpace(request.Comment))
    {
        return Results.BadRequest(new ApiError(
            "INVALID_REJECTION",
            "Khi tu choi tai lieu bat buoc phai nhap nguoi thuc hien va ly do tu choi."));
    }

    if (!entity.Approver.Equals(request.PerformedBy.Trim(), StringComparison.OrdinalIgnoreCase))
    {
        return Results.BadRequest(new ApiError(
            "UNAUTHORIZED_APPROVER",
            $"Nguoi duyet duoc chi dinh la '{entity.Approver}', khong phai '{request.PerformedBy}'."));
    }

    if (entity.Status != "Submitted")
    {
        return Results.Conflict(new ApiError(
            "INVALID_STATE_TRANSITION",
            $"Chi co the tu choi tai lieu o trang thai Submitted. Trang thai hien tai: {entity.Status}."));
    }

    var now = DateTimeOffset.UtcNow;
    entity.Status = "Rejected";
    entity.UpdatedAt = now;
    entity.History.Add(new ApprovalHistoryEntity(
        Id: Guid.NewGuid(),
        Action: "Rejected",
        FromStatus: "Submitted",
        ToStatus: "Rejected",
        PerformedBy: request.PerformedBy.Trim(),
        Comment: request.Comment.Trim(),
        Timestamp: now
    ));

    return Results.Ok(MapToDetailDto(entity));
});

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