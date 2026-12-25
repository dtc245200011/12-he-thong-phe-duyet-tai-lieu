using System.Text;
using System.Text.Json;
using Document.Contracts;
using RabbitMQ.Client;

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

    public async Task PublishAsync(string routingKey, DocumentEvent @event, CancellationToken cancellationToken = default)
    {
        try
        {
            await using var connection = await _factory.CreateConnectionAsync(cancellationToken);
            await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

            // Khai báo Topic Exchange bền vững
            await channel.ExchangeDeclareAsync(
                exchange: EventNames.Exchange,
                type: ExchangeType.Topic,
                durable: true,
                autoDelete: false,
                arguments: null,
                cancellationToken: cancellationToken);

            var json = JsonSerializer.Serialize(@event);
            var body = Encoding.UTF8.GetBytes(json);

            var properties = new BasicProperties
            {
                ContentType = "application/json",
                MessageId = @event.EventId,
                Type = @event.EventType,
                Persistent = true
            };

            await channel.BasicPublishAsync(
                exchange: EventNames.Exchange,
                routingKey: routingKey,
                mandatory: false,
                basicProperties: properties,
                body: body,
                cancellationToken: cancellationToken);

            _logger.LogInformation(
                "[RabbitMQ Pub/Sub] Da phat su kien {EventId} | Exchange='{Exchange}' | RoutingKey='{RoutingKey}'",
                @event.EventId, EventNames.Exchange, routingKey);
        }
        catch (Exception ex)
        {
            _logger.LogError(
                ex,
                "[RabbitMQ Pub/Sub] Khong the phat su kien {EventId} ({RoutingKey}). Kiem tra broker da chay chua.",
                @event.EventId, routingKey);
        }
    }
}