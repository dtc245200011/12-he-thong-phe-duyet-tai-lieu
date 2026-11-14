using System.Net;
using System.Net.Http.Json;

var apiBaseUrl = args.Length > 0 ? args[0] : "http://localhost:5000";
using var http = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };

Console.WriteLine("=== KIEM THU RESTFUL API - BUOI 2 ===\n");

// 1. Tạo tài liệu số 1 (Luồng phê duyệt thành công)
var createRes1 = await http.PostAsJsonAsync("/documents", new CreateDocumentRequest(
    "Ke hoach trien khai he thong Q4",
    "Chi tiet lo trinh ha tang va nhan su",
    "sv01",
    "giangvien01"
));

if (createRes1.StatusCode != HttpStatusCode.Created)
{
    await PrintErrorAsync(createRes1);
    return;
}

var doc1 = await createRes1.Content.ReadFromJsonAsync<DocumentDetailDto>();
Console.WriteLine($"[1] Tao tai lieu 1 thanh cong (201 Created). Location: {createRes1.Headers.Location}");

// 2. Thử nghiệm luồng lỗi: Phê duyệt tài liệu khi đang ở trạng thái Draft (Kỳ vọng: 409 Conflict)
Console.WriteLine("\n[2] Thu phe duyet tai lieu khi dang o trang thai Draft:");
var prematureApproveRes = await http.PostAsJsonAsync(
    $"/documents/{doc1!.Id}/approve",
    new ReviewDocumentRequest("giangvien01", "Duyet som"));
await PrintErrorAsync(prematureApproveRes);

// 3. Gửi duyệt tài liệu 1 (Draft -> Submitted)
var submitRes1 = await http.PostAsync($"/documents/{doc1.Id}/submit", null);
var submittedDoc1 = await submitRes1.Content.ReadFromJsonAsync<DocumentDetailDto>();
Console.WriteLine($"\n[3] Da gui duyet tai lieu 1 -> Trang thai: {submittedDoc1?.Status}");

// 4. Phê duyệt tài liệu 1 (Submitted -> Approved)
var approveRes1 = await http.PostAsJsonAsync(
    $"/documents/{doc1.Id}/approve",
    new ReviewDocumentRequest("giangvien01", "Noi dung dat yeu cau, dong y duyet."));
var approvedDoc1 = await approveRes1.Content.ReadFromJsonAsync<DocumentDetailDto>();
Console.WriteLine($"[4] Da phe duyet tai lieu 1 -> Trang thai: {approvedDoc1?.Status}");

// 5. Tạo tài liệu số 2, gửi duyệt và từ chối (Submitted -> Rejected)
var createRes2 = await http.PostAsJsonAsync("/documents", new CreateDocumentRequest(
    "To trinh xin tam ung kinh phi",
    "Chua co bang ke chi tiet",
    "sv02",
    "giangvien01"
));
var doc2 = await createRes2.Content.ReadFromJsonAsync<DocumentDetailDto>();
await http.PostAsync($"/documents/{doc2!.Id}/submit", null);

var rejectRes2 = await http.PostAsJsonAsync(
    $"/documents/{doc2.Id}/reject",
    new ReviewDocumentRequest("giangvien01", "Thieu bang ke chung tu dinh kem."));
var rejectedDoc2 = await rejectRes2.Content.ReadFromJsonAsync<DocumentDetailDto>();
Console.WriteLine($"[5] Da tu choi tai lieu 2 -> Trang thai: {rejectedDoc2?.Status}");

// 6. Tra cứu tài liệu có lọc theo query string (?status=Approved&approver=giangvien01)
var filteredList = await http.GetFromJsonAsync<List<DocumentSummaryDto>>(
    "/documents?status=Approved&approver=giangvien01");
Console.WriteLine($"\n[6] Ket qua loc (status=Approved, approver=giangvien01): {filteredList?.Count} tai lieu");
foreach (var d in filteredList ?? [])
{
    Console.WriteLine($"    - {d.Title} [{d.Status}]");
}

// 7. Đọc chi tiết tài liệu 1 kèm lịch sử xử lý (GET /documents/{id})
var detail = await http.GetFromJsonAsync<DocumentDetailDto>($"/documents/{doc1.Id}");
Console.WriteLine($"\n[7] Lich su xu ly cua '{detail?.Title}':");
foreach (var h in detail?.History ?? [])
{
    Console.WriteLine($"    * {h.Timestamp:HH:mm:ss} | {h.Action}: {h.FromStatus} -> {h.ToStatus} (Boi: {h.PerformedBy}) - \"{h.Comment}\"");
}

// 8. Thử gọi một ID không tồn tại để quan sát 404 Not Found
Console.WriteLine("\n[8] Thu truy van ID khong ton tai:");
var notFoundRes = await http.GetAsync($"/documents/{Guid.NewGuid()}");
await PrintErrorAsync(notFoundRes);

static async Task PrintErrorAsync(HttpResponseMessage response)
{
    var error = await response.Content.ReadFromJsonAsync<ApiError>();
    Console.WriteLine($"    -> HTTP {(int)response.StatusCode} ({response.StatusCode}) | {error?.Code}: {error?.Message}");
}

// DTOs phía Client (Hợp đồng giao tiếp)
record CreateDocumentRequest(string Title, string Content, string CreatedBy, string Approver);
record ReviewDocumentRequest(string PerformedBy, string? Comment);
record DocumentSummaryDto(Guid Id, string Title, string CreatedBy, string Approver, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
record ApprovalHistoryDto(string Action, string FromStatus, string ToStatus, string PerformedBy, string? Comment, DateTimeOffset Timestamp);
record DocumentDetailDto(Guid Id, string Title, string Content, string CreatedBy, string Approver, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, List<ApprovalHistoryDto> History);
record ApiError(string Code, string Message);