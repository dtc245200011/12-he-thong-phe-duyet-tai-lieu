using Document.Contracts;
using Microsoft.AspNetCore.Connections;
using RabbitMQ.Client;
using System.Text;
using System.Text.Json;

namespace Document.Api.Messaging;

public sealed class RabbitMqNotificationPublisher
{
    private readonly ConnectionFactory _factory;
    private readonly ILogger<RabbitMqNotificationPublisher> _logger;

    public RabbitMqNotificationPublisher(
        IConfiguration configuration,
        ILogger<RabbitMqNotificationPublisher> logger)
    {
        var hostName = configuration["RabbitMQ:HostName"] ?? "localhost";
        _factory = new ConnectionFactory { HostName = hostName };
        _logger = logger;
    }

    public async Task PublishAsync(DocumentNotificationMessage message, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await _factory.CreateConnectionAsync(cancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

            await channel.QueueDeclareAsync(
                queue: QueueNames.NotificationQueue,
                durable: true,
                exclusive: false,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken);

            var json = JsonSerializer.Serialize(message);
            var body = Encoding.UTF8.GetBytes(json);

            var properties = new BasicProperties
            {
                ContentType = "application/json",
                MessageId = message.MessageId,
                Persistent = true
            };

            await channel.BasicPublishAsync(
                exchange: string.Empty,
                routingKey: QueueNames.NotificationQueue,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            _logger.LogInformation(
                "[RabbitMQ] Da publish thong diep {MessageId} ({EventType}) vao queue '{Queue}' cho nguoi nhan '{Recipient}'.",
                message.MessageId, message.EventType, QueueNames.NotificationQueue, message.Recipient);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "[RabbitMQ] Khong the publish thong diep {MessageId} cho tai lieu {DocumentId}. Kiem tra broker da chay chua.",
                message.MessageId, message.DocumentId);
        }
    }
}