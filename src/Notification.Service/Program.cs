using System.Collections.Concurrent;
using System.Text;
using System.Text.Json;
using Document.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

Console.OutputEncoding = Encoding.UTF8;

var bindingPattern = args.Length > 0 && !string.IsNullOrWhiteSpace(args[0])
    ? args[0].Trim()
    : "document.*";

var hostName = Environment.GetEnvironmentVariable("RabbitMQ__HostName") ?? "localhost";

// Tạo tên queue duy nhất theo pattern để dễ quan sát trên Management UI
var safePattern = bindingPattern
    .Replace("*", "star")
    .Replace("#", "hash")
    .Replace(".", "_");
var queueName = $"doc.sub.{safePattern}";

// Bộ nhớ khử trùng lặp EventId trong phạm vi 1 tiến trình
var processedIds = new ConcurrentDictionary<string, byte>(StringComparer.Ordinal);

Console.WriteLine($"[Subscriber | Pattern='{bindingPattern}'] Dang ket noi RabbitMQ tai '{hostName}'...");

var factory = new ConnectionFactory { HostName = hostName };
await using var connection = await factory.CreateConnectionAsync();
await using var channel = await connection.CreateChannelAsync();

// 1. Khai báo Topic Exchange khớp với Publisher
await channel.ExchangeDeclareAsync(
    exchange: EventNames.Exchange,
    type: ExchangeType.Topic,
    durable: true,
    autoDelete: false,
    arguments: null);

// 2. Tạo queue riêng (exclusive, tự xóa khi subscriber tắt - theo đúng mẫu bài 7.2)
await channel.QueueDeclareAsync(
    queue: queueName,
    durable: false,
    exclusive: true,
    autoDelete: true,
    arguments: null);

// 3. Bind queue vào Topic Exchange với routing pattern
await channel.QueueBindAsync(
    queue: queueName,
    exchange: EventNames.Exchange,
    routingKey: bindingPattern);

var consumer = new AsyncEventingBasicConsumer(channel);

consumer.ReceivedAsync += async (_, eventArgs) =>
{
    var rawJson = Encoding.UTF8.GetString(eventArgs.Body.Span);
    Console.WriteLine($"\n[NHAN SU KIEN | RoutingKey='{eventArgs.RoutingKey}' | Queue='{queueName}']");

    try
    {
        var evt = JsonSerializer.Deserialize<DocumentEvent>(
            rawJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (evt is null || string.IsNullOrWhiteSpace(evt.EventId))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("  [NACK] Su kien thieu EventId hoac sai cau truc -> loai bo.");
            Console.ResetColor();
            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
            return;
        }

        // Kiểm tra khử trùng lặp theo EventId (Idempotency)
        if (!processedIds.TryAdd(evt.EventId, 0))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine($"  [BO QUA - TRUNG LAP] EventId '{evt.EventId}' da duoc xu ly truoc do. Gui ACK.");
            Console.ResetColor();
            await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);
            return;
        }

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"  EventId  : {evt.EventId} (Version: {evt.Version})");
        Console.WriteLine($"  EventType: {evt.EventType} -> Trang thai: {evt.NewStatus}");
        Console.WriteLine($"  Tai lieu : {evt.Title} ({evt.DocumentId})");
        Console.WriteLine($"  Nguoi nhan: {evt.Recipient} | Noi dung: {evt.Message}");
        Console.ResetColor();

        // Mô phỏng xử lý sự kiện
        await Task.Delay(500);

        await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  [ACK] Da xu ly thanh cong EventId '{evt.EventId}'.");
        Console.ResetColor();
    }
    catch (JsonException ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  [NACK] Loi JSON: {ex.Message} -> loai bo (requeue=false).");
        Console.ResetColor();
        await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  [NACK] Loi he thong: {ex.Message} -> loai bo (requeue=false).");
        Console.ResetColor();
        await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
    }
};

await channel.BasicConsumeAsync(
    queue: queueName,
    autoAck: false,
    consumer: consumer);

Console.WriteLine($"[Subscriber] Dang lang nghe Exchange='{EventNames.Exchange}' | Queue='{queueName}' | Pattern='{bindingPattern}'.");
Console.WriteLine("Nhan Ctrl+C de dung.");

var cts = new CancellationTokenSource();
Console.CancelKeyPress += (_, e) =>
{
    e.Cancel = true;
    cts.Cancel();
};

try
{
    await Task.Delay(Timeout.Infinite, cts.Token);
}
catch (TaskCanceledException)
{
    Console.WriteLine("[Subscriber] Dang dong ket noi RabbitMQ...");
}