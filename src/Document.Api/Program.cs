var builder = WebApplication.CreateBuilder(args);
var app = builder.Build();

// Dữ liệu lưu tạm trong bộ nhớ cho Buổi 1
var documents = new List<DocumentItem>();

// 1. Endpoint kiểm tra trạng thái dịch vụ
app.MapGet("/", () => Results.Ok(new
{
    service = "Document.Api",
    status = "running"
}));

// 2. Lấy danh sách tài liệu
app.MapGet("/documents", () => Results.Ok(documents));

// 3. Tạo tài liệu mới (trạng thái mặc định: Draft)
app.MapPost("/documents", (CreateDocumentInput input) =>
{
    if (string.IsNullOrWhiteSpace(input.Title) ||
        string.IsNullOrWhiteSpace(input.CreatedBy) ||
        string.IsNullOrWhiteSpace(input.Approver))
    {
        return Results.BadRequest(new { message = "Thieu thong tin tai lieu, nguoi tao hoac nguoi duyet." });
    }

    var doc = new DocumentItem(
        Id: Guid.NewGuid(),
        Title: input.Title.Trim(),
        Content: input.Content?.Trim() ?? "",
        CreatedBy: input.CreatedBy.Trim(),
        Approver: input.Approver.Trim(),
        Status: "Draft",
        CreatedAt: DateTimeOffset.UtcNow
    );

    documents.Add(doc);
    return Results.Created($"/documents/{doc.Id}", doc);
});

// 4. Gửi tài liệu vào quy trình phê duyệt (Draft -> Submitted)
app.MapPost("/documents/{id:guid}/submit", (Guid id) =>
{
    var index = documents.FindIndex(d => d.Id == id);
    if (index == -1)
    {
        return Results.NotFound(new { message = "Khong tim thay tai lieu." });
    }

    var current = documents[index];
    var updated = current with { Status = "Submitted" };
    documents[index] = updated;

    return Results.Ok(updated);
});

app.Run();

record CreateDocumentInput(string Title, string Content, string CreatedBy, string Approver);

record DocumentItem(
    Guid Id,
    string Title,
    string Content,
    string CreatedBy,
    string Approver,
    string Status,
    DateTimeOffset CreatedAt);