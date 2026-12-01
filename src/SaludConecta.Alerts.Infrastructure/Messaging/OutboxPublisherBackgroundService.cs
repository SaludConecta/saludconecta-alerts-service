using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using SaludConecta.Alerts.Infrastructure.Configuration;
using SaludConecta.Alerts.Infrastructure.Persistence;

namespace SaludConecta.Alerts.Infrastructure.Messaging;

public sealed record IntegrationEventEnvelope(
    [property: JsonPropertyName("eventId")] Guid EventId,
    [property: JsonPropertyName("eventType")] string EventType,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("occurredAt")] DateTimeOffset OccurredAt,
    [property: JsonPropertyName("correlationId")] string CorrelationId,
    [property: JsonPropertyName("producer")] string Producer,
    [property: JsonPropertyName("payload")] JsonElement Payload);

public sealed class OutboxPublisherBackgroundService : BackgroundService
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqOptions _options;
    private readonly ILogger<OutboxPublisherBackgroundService> _logger;

    public OutboxPublisherBackgroundService(
        IServiceScopeFactory scopeFactory,
        IOptions<RabbitMqOptions> options,
        ILogger<OutboxPublisherBackgroundService> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("RabbitMQ Outbox publisher is disabled by configuration.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await PublishPendingMessagesAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "Error while publishing outbox messages. Will retry.");
            }

            await Task.Delay(TimeSpan.FromSeconds(1), stoppingToken);
        }
    }

    private async Task PublishPendingMessagesAsync(CancellationToken cancellationToken)
    {
        using var scope = _scopeFactory.CreateScope();
        var dbContext = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();

        var pending = await dbContext.OutboxMessages
            .Where(m => m.ProcessedAt == null)
            .OrderBy(m => m.OccurredAt)
            .Take(20)
            .ToListAsync(cancellationToken);

        if (pending.Count == 0)
            return;

        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.Username,
            Password = _options.Password
        };

        await using var connection = await factory.CreateConnectionAsync(cancellationToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: cancellationToken);

        await channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: cancellationToken);

        foreach (var message in pending)
        {
            try
            {
                using var payloadDoc = JsonDocument.Parse(message.Payload);
                var envelope = new IntegrationEventEnvelope(
                    EventId: message.EventId,
                    EventType: message.EventType,
                    Version: message.Version,
                    OccurredAt: message.OccurredAt,
                    CorrelationId: message.CorrelationId,
                    Producer: "alerts-service",
                    Payload: payloadDoc.RootElement.Clone());

                var body = Encoding.UTF8.GetBytes(JsonSerializer.Serialize(envelope, JsonOptions));
                var properties = new BasicProperties
                {
                    ContentType = "application/json",
                    DeliveryMode = DeliveryModes.Persistent,
                    MessageId = message.EventId.ToString("D"),
                    CorrelationId = message.CorrelationId
                };

                await channel.BasicPublishAsync(
                    exchange: _options.ExchangeName,
                    routingKey: message.RoutingKey,
                    mandatory: false,
                    basicProperties: properties,
                    body: body,
                    cancellationToken: cancellationToken);

                message.ProcessedAt = DateTimeOffset.UtcNow;
                message.LastError = null;

                _logger.LogInformation(
                    "Published outbox event {EventType} ({EventId}) to {RoutingKey}. CorrelationId: {CorrelationId}",
                    message.EventType,
                    message.EventId,
                    message.RoutingKey,
                    message.CorrelationId);
            }
            catch (Exception ex)
            {
                message.RetryCount++;
                message.LastError = ex.Message.Length > 1000 ? ex.Message[..1000] : ex.Message;
                _logger.LogError(
                    ex,
                    "Failed to publish outbox event {EventType} ({EventId}). Retry {RetryCount}. CorrelationId: {CorrelationId}",
                    message.EventType,
                    message.EventId,
                    message.RetryCount,
                    message.CorrelationId);
            }
        }

        await dbContext.SaveChangesAsync(cancellationToken);
    }
}
