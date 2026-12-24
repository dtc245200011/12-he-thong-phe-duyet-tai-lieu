using System.Net.Http.Json;
using Microsoft.AspNetCore.SignalR.Client;
Console.InputEncoding = System.Text.Encoding.Unicode;
Console.OutputEncoding = System.Text.Encoding.UTF8;

var apiBaseUrl = args.Length > 0 ? args[0] : "http://localhost:5000";
var username = args.Length > 1 ? args[1] : null;

if (string.IsNullOrWhiteSpace(username))
{
    Console.Write("Nhap ten tai khoan cua ban (vi du: sv01 hoac giangvien01): ");
    username = Console.ReadLine()?.Trim();
    if (string.IsNullOrWhiteSpace(username)) username = "sv01";
}

using var http = new HttpClient { BaseAddress = new Uri(apiBaseUrl) };

// 1. Khởi tạo kết nối SignalR tới Hub
var hubConnection = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl.TrimEnd('/')}/hubs/documents")
    .WithAutomaticReconnect()
    .Build();

// Đăng ký lắng nghe sự kiện thông báo đẩy từ Server
hubConnection.On<DocumentNotificationDto>("DocumentNotification", notification =>
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine();
    Console.WriteLine($"[THONG BAO REAL-TIME | {notification.Timestamp:HH:mm:ss}]");
    Console.WriteLine($"  Su kien  : {notification.EventType} -> Trang thai: {notification.NewStatus}");
    Console.WriteLine($"  Tai lieu : {notification.Title} ({notification.DocumentId})");
    Console.WriteLine($"  Noi dung : {notification.Message}");
    Console.ResetColor();
    Console.Write("\nChon chuc nang (1-5, 0 de thoat): ");
});

try
{
    await hubConnection.StartAsync();
    await hubConnection.InvokeAsync("JoinUserChannel", username);
    Console.WriteLine($"Da ket noi SignalR thanh cong voi tai khoan '{username}' tai {apiBaseUrl}/hubs/documents");
}
catch (Exception ex)
{
    Console.WriteLine($"Khong the ket noi SignalR: {ex.Message}");
    return;
}

// 2. Vòng lặp menu tương tác (giữ tiến trình chạy để nhận thông báo)
while (true)
{
    Console.WriteLine("\n--- MENU HE THONG PHE DUYET TAI LIEU ---");
    Console.WriteLine("1. Tao tai lieu moi (Draft)");
    Console.WriteLine("2. Gui tai lieu di phe duyet (Submit)");
    Console.WriteLine("3. Phe duyet tai lieu (Approve)");
    Console.WriteLine("4. Tu choi tai lieu (Reject)");
    Console.WriteLine("5. Xem danh sach tai lieu");
    Console.WriteLine("0. Thoat");
    Console.Write("Chon chuc nang (1-5, 0 de thoat): ");

    var choice = Console.ReadLine()?.Trim();
    if (choice == "0") break;

    switch (choice)
    {
        case "1":
            Console.Write("Tieu de tai lieu: ");
            var title = Console.ReadLine() ?? "";
            Console.Write("Noi dung: ");
            var content = Console.ReadLine() ?? "";
            Console.Write("Nguoi phe duyet (vi du: giangvien01): ");
            var approver = Console.ReadLine() ?? "";

            var createRes = await http.PostAsJsonAsync("/documents",
                new CreateDocumentRequest(title, content, username, approver));
            await PrintResultAsync(createRes);
            break;

        case "2":
            Console.Write("Nhap ID tai lieu can gui duyet: ");
            if (Guid.TryParse(Console.ReadLine(), out var submitId))
            {
                var submitRes = await http.PostAsync($"/documents/{submitId}/submit", null);
                await PrintResultAsync(submitRes);
            }
            else Console.WriteLine("ID khong hop le.");
            break;

        case "3":
            Console.Write("Nhap ID tai lieu can phe duyet: ");
            if (Guid.TryParse(Console.ReadLine(), out var approveId))
            {
                Console.Write("Ghi chu phe duyet: ");
                var comment = Console.ReadLine();
                var approveRes = await http.PostAsJsonAsync($"/documents/{approveId}/approve",
                    new ReviewDocumentRequest(username, comment));
                await PrintResultAsync(approveRes);
            }
            else Console.WriteLine("ID khong hop le.");
            break;

        case "4":
            Console.Write("Nhap ID tai lieu can tu choi: ");
            if (Guid.TryParse(Console.ReadLine(), out var rejectId))
            {
                Console.Write("Ly do tu choi (bat buoc): ");
                var reason = Console.ReadLine();
                var rejectRes = await http.PostAsJsonAsync($"/documents/{rejectId}/reject",
                    new ReviewDocumentRequest(username, reason));
                await PrintResultAsync(rejectRes);
            }
            else Console.WriteLine("ID khong hop le.");
            break;

        case "5":
            var list = await http.GetFromJsonAsync<List<DocumentSummaryDto>>("/documents");
            Console.WriteLine($"\nDanh sach tai lieu ({list?.Count ?? 0}):");
            foreach (var d in list ?? [])
            {
                Console.WriteLine($"- {d.Id} | [{d.Status}] {d.Title} (Tao: {d.CreatedBy}, Duyet: {d.Approver})");
            }
            break;

        default:
            Console.WriteLine("Lua chon khong hop le.");
            break;
    }
}

await hubConnection.DisposeAsync();

static async Task PrintResultAsync(HttpResponseMessage response)
{
    var rawBody = await response.Content.ReadAsStringAsync();

    if (response.IsSuccessStatusCode)
    {
        var doc = System.Text.Json.JsonSerializer.Deserialize<DocumentDetailDto>(
            rawBody,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });
        Console.WriteLine($"-> Thanh cong ({(int)response.StatusCode}): ID = {doc?.Id} | Trang thai = {doc?.Status}");
        return;
    }

    try
    {
        var error = System.Text.Json.JsonSerializer.Deserialize<ApiError>(
            rawBody,
            new System.Text.Json.JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (!string.IsNullOrWhiteSpace(error?.Code))
        {
            Console.WriteLine($"-> Loi ({(int)response.StatusCode}): {error.Code} - {error.Message}");
            return;
        }
    }
    catch
    {
        // Body không phải JSON (ví dụ text/plain từ ASP.NET Core)
    }

    Console.WriteLine($"-> Loi ({(int)response.StatusCode}): {rawBody}");
}

record CreateDocumentRequest(string Title, string Content, string CreatedBy, string Approver);
record ReviewDocumentRequest(string PerformedBy, string? Comment);
record DocumentSummaryDto(Guid Id, string Title, string CreatedBy, string Approver, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
record ApprovalHistoryDto(string Action, string FromStatus, string ToStatus, string PerformedBy, string? Comment, DateTimeOffset Timestamp);
record DocumentDetailDto(Guid Id, string Title, string Content, string CreatedBy, string Approver, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, List<ApprovalHistoryDto> History);
record ApiError(string Code, string Message);
record DocumentNotificationDto(Guid DocumentId, string Title, string EventType, string NewStatus, string PerformedBy, string Message, DateTimeOffset Timestamp);