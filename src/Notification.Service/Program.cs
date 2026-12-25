using System.Text;
using System.Text.Json;
using Document.Contracts;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;

Console.OutputEncoding = Encoding.UTF8;

var hostName = args.Length > 0
    ? args[0]
    : Environment.GetEnvironmentVariable("RabbitMQ__HostName") ?? "localhost";

Console.WriteLine($"[Notification.Service] Dang ket noi toi RabbitMQ tai '{hostName}'...");

var factory = new ConnectionFactory { HostName = hostName };

await using var connection = await factory.CreateConnectionAsync();
await using var channel = await connection.CreateChannelAsync();

// Khai báo đúng hàng đợi durable giống Producer
await channel.QueueDeclareAsync(
    queue: QueueNames.NotificationQueue,
    durable: true,
    exclusive: false,
    autoDelete: false,
    arguments: null);

// Chỉ nhận tối đa 1 thông điệp chưa ack tại một thời điểm (điều tiết tải)
await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 1, global: false);

var consumer = new AsyncEventingBasicConsumer(channel);

consumer.ReceivedAsync += async (_, eventArgs) =>
{
    var rawJson = Encoding.UTF8.GetString(eventArgs.Body.Span);
    Console.WriteLine($"\n[NHAN TU QUEUE | DeliveryTag={eventArgs.DeliveryTag}]");
    Console.WriteLine($"  Raw JSON: {rawJson}");

    try
    {
        var message = JsonSerializer.Deserialize<DocumentNotificationMessage>(
            rawJson,
            new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

        if (message is null || string.IsNullOrWhiteSpace(message.EventType) || string.IsNullOrWhiteSpace(message.Recipient))
        {
            Console.ForegroundColor = ConsoleColor.Yellow;
            Console.WriteLine("  [NACK] Thong diep thieu truong bat buoc -> loai bo (requeue=false).");
            Console.ResetColor();

            await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
            return;
        }

        Console.ForegroundColor = ConsoleColor.Cyan;
        Console.WriteLine($"  Dang xu ly gui thong bao [{message.EventType}] toi '{message.Recipient}'...");
        Console.WriteLine($"  Tai lieu : {message.Title} ({message.DocumentId})");
        Console.WriteLine($"  Noi dung : {message.Content}");
        Console.ResetColor();

        // Mô phỏng tác vụ gửi email/thông báo nền tốn thời gian (2 giây)
        await Task.Delay(TimeSpan.FromSeconds(2));

        // Chỉ gửi ACK sau khi xử lý hoàn tất
        await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false);

        Console.ForegroundColor = ConsoleColor.Green;
        Console.WriteLine($"  [ACK] Hoan thanh luc {DateTimeOffset.Now:HH:mm:ss} (MessageId: {message.MessageId})");
        Console.ResetColor();
    }
    catch (JsonException ex)
    {
        // Bắt lỗi JSON sai định dạng để Worker không bị sập
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  [NACK] Loi giai ma JSON: {ex.Message} -> loai bo (requeue=false).");
        Console.ResetColor();

        await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
    }
    catch (Exception ex)
    {
        Console.ForegroundColor = ConsoleColor.Red;
        Console.WriteLine($"  [NACK] Loi xu ly he thong: {ex.Message} -> loai bo (requeue=false).");
        Console.ResetColor();

        await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false);
    }
};

await channel.BasicConsumeAsync(
    queue: QueueNames.NotificationQueue,
    autoAck: false,
    consumer: consumer);

Console.WriteLine($"[Notification.Service] Dang lang nghe queue '{QueueNames.NotificationQueue}'. Nhan Ctrl+C de dung.");

// Giữ Worker chạy cho tới khi bấm Ctrl+C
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
    Console.WriteLine("[Notification.Service] Dang dong ket noi RabbitMQ...");
}