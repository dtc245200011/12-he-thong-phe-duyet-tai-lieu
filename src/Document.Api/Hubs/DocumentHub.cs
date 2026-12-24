using System.Collections.Concurrent;
using Microsoft.AspNetCore.SignalR;

namespace Document.Api.Hubs;

// Dịch vụ theo dõi và thống kê các kết nối SignalR đang hoạt động (an toàn đa luồng)
public sealed class ConnectionTracker
{
    private readonly ConcurrentDictionary<string, string> _connections = new();

    public int Add(string connectionId)
    {
        _connections[connectionId] = "chua-dinh-danh";
        return _connections.Count;
    }

    public int SetUser(string connectionId, string username)
    {
        _connections[connectionId] = username;
        return _connections.Count;
    }

    public (string Username, int RemainingCount) Remove(string connectionId)
    {
        _connections.TryRemove(connectionId, out var username);
        return (username ?? "chua-dinh-danh", _connections.Count);
    }

    public int ActiveCount => _connections.Count;

    public IReadOnlyList<object> GetActiveConnections() =>
        _connections.Select(kv => (object)new
        {
            connectionId = kv.Key,
            username = kv.Value
        }).ToList();
}

public sealed class DocumentHub : Hub
{
    private readonly ILogger<DocumentHub> _logger;
    private readonly ConnectionTracker _tracker;

    public DocumentHub(ILogger<DocumentHub> logger, ConnectionTracker tracker)
    {
        _logger = logger;
        _tracker = tracker;
    }

    public static string GetUserGroup(string username) =>
        $"user:{username.Trim().ToLowerInvariant()}";

    public override async Task OnConnectedAsync()
    {
        var count = _tracker.Add(Context.ConnectionId);
        var msg = $"[+] Client KET NOI SignalR: {Context.ConnectionId} | Tong ket noi dang co: {count}";

        _logger.LogInformation("{Message}", msg);
        await Clients.All.SendAsync("SystemMessage", msg);

        await base.OnConnectedAsync();
    }

    public async Task JoinUserChannel(string username)
    {
        if (string.IsNullOrWhiteSpace(username)) return;

        var normalizedUser = username.Trim();
        var groupName = GetUserGroup(normalizedUser);
        await Groups.AddToGroupAsync(Context.ConnectionId, groupName);

        var count = _tracker.SetUser(Context.ConnectionId, normalizedUser);
        var msg = $"[*] '{normalizedUser}' ({Context.ConnectionId}) da tham gia kenh {groupName} | Dang online: {count}";

        _logger.LogInformation("{Message}", msg);
        await Clients.All.SendAsync("SystemMessage", msg);
    }

    public override async Task OnDisconnectedAsync(Exception? exception)
    {
        var (username, remaining) = _tracker.Remove(Context.ConnectionId);
        var msg = $"[-] Client NGAT KET NOI SignalR: {Context.ConnectionId} (user: {username}) | Tong ket noi con lai: {remaining}";

        _logger.LogInformation("{Message}", msg);
        await Clients.All.SendAsync("SystemMessage", msg);

        await base.OnDisconnectedAsync(exception);
    }
}