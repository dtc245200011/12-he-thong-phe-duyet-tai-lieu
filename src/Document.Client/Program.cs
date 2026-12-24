using System.Net.Http.Json;
using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.SignalR.Client;

Console.InputEncoding = Encoding.Unicode;
Console.OutputEncoding = Encoding.UTF8;

var apiBaseUrl = args.Length > 0 ? args[0] : "http://localhost:5000";
var username = args.Length > 1 ? args[1] : null;

if (string.IsNullOrWhiteSpace(username))
{
    Console.Write("Nhap ten tai khoan cua ban (vi du: sv01 hoac giangvien01): ");
    username = Console.ReadLine()?.Trim();
    if (string.IsNullOrWhiteSpace(username)) username = "sv01";
}

using var http = new HttpClient
{
    BaseAddress = new Uri(apiBaseUrl),
    Timeout = TimeSpan.FromSeconds(10)
};

// 1. Khởi tạo kết nối SignalR kèm các sự kiện theo dõi mất/khôi phục kết nối
var hubConnection = new HubConnectionBuilder()
    .WithUrl($"{apiBaseUrl.TrimEnd('/')}/hubs/documents")
    .WithAutomaticReconnect()
    .Build();

hubConnection.Reconnecting += ex =>
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"\n[CANH BAO] Mat ket noi toi server ({apiBaseUrl}). Dang thu ket noi lai...");
    if (ex is not null) Console.WriteLine($"  Chi tiet: {ex.Message}");
    Console.ResetColor();
    return Task.CompletedTask;
};

hubConnection.Reconnected += async _ =>
{
    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine($"\n[DA KET NOI LAI] Server da hoat dong tro lai. Dang tham gia lai kenh '{username}'...");
    Console.ResetColor();
    try
    {
        await hubConnection.InvokeAsync("JoinUserChannel", username);
    }
    catch (Exception ex)
    {
        Console.WriteLine($"[LOI] Khong the tham gia lai kenh: {ex.Message}");
    }
};

hubConnection.Closed += ex =>
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine("\n[NGAT KET NOI] Ket noi SignalR toi server da dong hoan toan.");
    if (ex is not null) Console.WriteLine($"  Ly do: {ex.Message}");
    Console.ResetColor();
    return Task.CompletedTask;
};

hubConnection.On<DocumentNotificationDto>("DocumentNotification", notification =>
{
    Console.ForegroundColor = ConsoleColor.Cyan;
    Console.WriteLine();
    Console.WriteLine($"[THONG BAO REAL-TIME | {notification.Timestamp:HH:mm:ss}]");
    Console.WriteLine($"  Su kien  : {notification.EventType} -> Trang thai: {notification.NewStatus}");
    Console.WriteLine($"  Tai lieu : {notification.Title} ({notification.DocumentId})");
    Console.WriteLine($"  Noi dung : {notification.Message}");
    Console.ResetColor();
    Console.Write("\nChon chuc nang (1-6, 0 de thoat): ");
});

hubConnection.On<string>("SystemMessage", message =>
{
    Console.ForegroundColor = ConsoleColor.DarkGray;
    Console.WriteLine($"\n[HE THONG] {message}");
    Console.ResetColor();
});

// Thử kết nối SignalR lúc khởi động (nếu server chưa bật vẫn không sập chương trình)
try
{
    await hubConnection.StartAsync();
    await hubConnection.InvokeAsync("JoinUserChannel", username);
    Console.WriteLine($"Da ket noi SignalR thanh cong voi tai khoan '{username}' tai {apiBaseUrl}/hubs/documents");
}
catch (Exception ex)
{
    Console.ForegroundColor = ConsoleColor.Red;
    Console.WriteLine($"[CANH BAO] Chua the ket noi SignalR toi server ({apiBaseUrl}): {ex.Message}");
    Console.WriteLine("Chuong trinh van chay. Hay kiem tra Document.Api da khoi dong chua.");
    Console.ResetColor();
}

// 2. Vòng lặp menu tương tác được bọc try-catch toàn diện
while (true)
{
    Console.WriteLine("\n--- MENU HE THONG PHE DUYET TAI LIEU ---");
    Console.WriteLine("1. Tao tai lieu moi (Draft)");
    Console.WriteLine("2. Gui tai lieu di phe duyet (Submit)");
    Console.WriteLine("3. Phe duyet tai lieu (Approve)");
    Console.WriteLine("4. Tu choi tai lieu (Reject)");
    Console.WriteLine("5. Xem danh sach tai lieu (REST GET)");
    Console.WriteLine("6. Truy van linh hoat bang GraphQL (POST /graphql)");
    Console.WriteLine("0. Thoat");
    Console.Write("Chon chuc nang (1-6, 0 de thoat): ");

    var choice = Console.ReadLine()?.Trim();
    if (choice == "0") break;

    try
    {
        switch (choice)
        {
            case "1":
                Console.Write("Tieu de tai lieu: ");
                var title = Console.ReadLine() ?? "";
                Console.Write("Noi dung: ");
                var content = Console.ReadLine() ?? "";
                Console.Write("Nguoi phe duyet (vi du: giangvien01): ");
                var approver = Console.ReadLine() ?? "";

                using (var createRes = await http.PostAsJsonAsync("/documents",
                    new CreateDocumentRequest(title, content, username, approver)))
                {
                    await PrintResultAsync(createRes);
                }
                break;

            case "2":
                Console.Write("Nhap ID tai lieu can gui duyet: ");
                if (Guid.TryParse(Console.ReadLine(), out var submitId))
                {
                    using var submitRes = await http.PostAsync($"/documents/{submitId}/submit", null);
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
                    using var approveRes = await http.PostAsJsonAsync($"/documents/{approveId}/approve",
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
                    using var rejectRes = await http.PostAsJsonAsync($"/documents/{rejectId}/reject",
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

            case "6":
                Console.WriteLine("\n--- CHON KICH BAN TRUY VAN GRAPHQL ---");
                Console.WriteLine("a. Chi lay tom tat: { documents { id title status } }");
                Console.WriteLine("b. Lay day du thong tin: { documents { id title content createdBy approver status historyCount } }");
                Console.WriteLine("c. Thu truong khong ton tai (test loi): { documents { id title price } }");
                Console.WriteLine("d. Tu nhap chuoi query GraphQL");
                Console.Write("Chon (a/b/c/d): ");
                var gqlChoice = Console.ReadLine()?.Trim().ToLowerInvariant();

                var gqlQuery = gqlChoice switch
                {
                    "a" => "{ documents { id title status } }",
                    "b" => "{ documents { id title content createdBy approver status historyCount } }",
                    "c" => "{ documents { id title price } }",
                    "d" => ReadCustomQuery(),
                    _ => "{ documents { id title status } }"
                };

                await SendGraphqlQueryAsync(http, gqlQuery);
                break;

            default:
                Console.WriteLine("Lua chon khong hop le.");
                break;
        }
    }
    catch (HttpRequestException ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[MAT KET NOI SERVER] Khong the gui yeu cau toi {apiBaseUrl}.");
        Console.WriteLine($"  Chi tiet: {ex.Message}");
        Console.WriteLine("  Vui long kiem tra Document.Api da chay chua roi thu lai.");
        Console.ResetColor();
    }
    catch (TaskCanceledException)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[TIMEOUT] Server tai {apiBaseUrl} phan hoi qua lau (> 10 giay).");
        Console.ResetColor();
    }
    catch (JsonException ex)
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine($"\n[LOI DU LIEU] Khong the doc JSON phan hoi tu server: {ex.Message}");
        Console.ResetColor();
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"\n[LOI KHONG MONG MUON] Da xay ra loi nhung chuong trinh van tiep tuc chay: {ex.Message}");
        Console.ResetColor();
    }
}

try
{
    await hubConnection.DisposeAsync();
}
catch
{
    // Bỏ qua lỗi khi đóng kết nối lúc thoát chương trình
}

static async Task PrintResultAsync(HttpResponseMessage response)
{
    var rawBody = await response.Content.ReadAsStringAsync();
    var jsonOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

    if (response.IsSuccessStatusCode)
    {
        var doc = JsonSerializer.Deserialize<DocumentDetailDto>(rawBody, jsonOptions);
        Console.WriteLine($"-> Thanh cong ({(int)response.StatusCode}): ID = {doc?.Id} | Trang thai = {doc?.Status}");
        return;
    }

    try
    {
        var error = JsonSerializer.Deserialize<ApiError>(rawBody, jsonOptions);
        if (!string.IsNullOrWhiteSpace(error?.Code))
        {
            Console.WriteLine($"-> Loi ({(int)response.StatusCode}): {error.Code} - {error.Message}");
            return;
        }
    }
    catch
    {
        // Body không phải JSON
    }

    Console.WriteLine($"-> Loi ({(int)response.StatusCode}): {rawBody}");
}

static string ReadCustomQuery()
{
    Console.Write("Nhap chuoi query (vi du: { documents { title approver } }): ");
    return Console.ReadLine() ?? "";
}

static async Task SendGraphqlQueryAsync(HttpClient http, string query)
{
    var prettyOptions = new JsonSerializerOptions { WriteIndented = true };
    var deserializeOptions = new JsonSerializerOptions { PropertyNameCaseInsensitive = true };

    Console.WriteLine($"\n[GraphQL] Gui query: {query}");
    using var response = await http.PostAsJsonAsync("/graphql", new ClientGraphqlRequest(query));
    var rawBody = await response.Content.ReadAsStringAsync();

    Console.WriteLine($"HTTP Status: {(int)response.StatusCode} ({response.StatusCode})");

    if (string.IsNullOrWhiteSpace(rawBody))
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine("Server tra ve body rong (kiem tra lai Document.Api da co endpoint POST /graphql chua).");
        Console.ResetColor();
        return;
    }

    var payload = JsonSerializer.Deserialize<ClientGraphqlResponse>(rawBody, deserializeOptions);

    if (!response.IsSuccessStatusCode || payload?.Errors is { Length: > 0 })
    {
        Console.ForegroundColor = ConsoleColor.Yellow;
        Console.WriteLine("Errors:");
        Console.WriteLine(JsonSerializer.Serialize(payload?.Errors ?? [], prettyOptions));
        Console.ResetColor();
        return;
    }

    Console.ForegroundColor = ConsoleColor.Green;
    Console.WriteLine("Data:");
    Console.WriteLine(JsonSerializer.Serialize(payload?.Data, prettyOptions));
    Console.ResetColor();
}

record CreateDocumentRequest(string Title, string Content, string CreatedBy, string Approver);
record ReviewDocumentRequest(string PerformedBy, string? Comment);
record DocumentSummaryDto(Guid Id, string Title, string CreatedBy, string Approver, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt);
record ApprovalHistoryDto(string Action, string FromStatus, string ToStatus, string PerformedBy, string? Comment, DateTimeOffset Timestamp);
record DocumentDetailDto(Guid Id, string Title, string Content, string CreatedBy, string Approver, string Status, DateTimeOffset CreatedAt, DateTimeOffset UpdatedAt, List<ApprovalHistoryDto> History);
record ApiError(string Code, string Message);
record DocumentNotificationDto(Guid DocumentId, string Title, string EventType, string NewStatus, string PerformedBy, string Message, DateTimeOffset Timestamp);
record ClientGraphqlRequest(string Query);
record ClientGraphqlResponse(JsonElement? Data, string[]? Errors);