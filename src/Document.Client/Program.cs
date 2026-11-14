using System.Net.Http.Json;

var apiBaseUrl = args.Length > 0 ? args[0] : "http://localhost:5000";

using var http = new HttpClient
{
    BaseAddress = new Uri(apiBaseUrl)
};

Console.WriteLine($"Ket noi toi Document API tai: {apiBaseUrl}\n");

// Buoc 1: Tao tai lieu moi
var newDoc = new CreateDocumentInput(
    Title: "De xuat mua sam thiet bi phong Lab",
    Content: "Noi dung chi tiet danh sach 10 may tram.",
    CreatedBy: "nguyen.van.a",
    Approver: "truong.phong.it"
);

var createResponse = await http.PostAsJsonAsync("/documents", newDoc);
createResponse.EnsureSuccessStatusCode();
var created = await createResponse.Content.ReadFromJsonAsync<DocumentItem>();
Console.WriteLine($"[1] Da tao tai lieu: {created?.Id} | Trang thai: {created?.Status}");

// Buoc 2: Gui tai lieu di phe duyet
var submitResponse = await http.PostAsync($"/documents/{created!.Id}/submit", null);
submitResponse.EnsureSuccessStatusCode();
var submitted = await submitResponse.Content.ReadFromJsonAsync<DocumentItem>();
Console.WriteLine($"[2] Da gui duyet: {submitted?.Id} | Trang thai moi: {submitted?.Status}");

// Buoc 3: Lay danh sach tai lieu hien co
var list = await http.GetFromJsonAsync<List<DocumentItem>>("/documents");
Console.WriteLine("\n[3] Danh sach tai lieu tren he thong:");
foreach (var item in list ?? [])
{
    Console.WriteLine($"- [{item.Status}] {item.Title} (Tao boi: {item.CreatedBy}, Duyet boi: {item.Approver})");
}

record CreateDocumentInput(string Title, string Content, string CreatedBy, string Approver);

record DocumentItem(
    Guid Id,
    string Title,
    string Content,
    string CreatedBy,
    string Approver,
    string Status,
    DateTimeOffset CreatedAt);