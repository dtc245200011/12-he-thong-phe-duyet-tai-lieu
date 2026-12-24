using Microsoft.AspNetCore.SignalR;

namespace Document.Api.Hubs;

public sealed class DocumentHub : Hub
{
    private readonly ILogger<DocumentHub> _logger;

    public DocumentHub(ILogger<DocumentHub> logger)
    {
        _logger = logger;
    }

    public static string GetUserGroup(string username) =>
        $"user:{username.Trim().ToLowerInvariant()}";

    // Client gọi hàm này ngay sau khi kết nối để đăng ký nhận thông báo của riêng mình
    public async Task JoinUserChannel(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return;

        var groupName = GetUserGroup(username);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);
        _logger.LogInformation("Connection {ConnectionId} da tham gia kenh {Group}", Context.ConnectionId, groupName);
    }

    public override Task OnConnectedAsync()
    {
        _logger.LogInformation("Client ket noi SignalR: {ConnectionId}", Context.ConnectionId);
        return base.OnConnectedAsync();
    }

    public override Task OnDisconnectedAsync(Exception? exception)
    {
        _logger.LogInformation("Client ngat ket noi SignalR: {ConnectionId}", Context.ConnectionId);
        return base.OnDisconnectedAsync(exception);
    }
}