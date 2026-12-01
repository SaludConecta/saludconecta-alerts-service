using System.Text;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.Hosting;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using RabbitMQ.Client;
using RabbitMQ.Client.Events;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Commands;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Infrastructure.Configuration;

namespace SaludConecta.Alerts.Infrastructure.Messaging;

public sealed class ClinicalSummaryUpdatedConsumer : BackgroundService
{
    public const string QueueName = "alerts-service.clinical-summary-updated";
    public const string DlqName = "alerts-service.clinical-summary-updated.dlq";
    public const string RoutingKey = "clinical-summary-updated";

    private const int MaxRetries = 3;
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);

    private readonly IServiceScopeFactory _scopeFactory;
    private readonly RabbitMqOptions _options;
    private readonly ILogger<ClinicalSummaryUpdatedConsumer> _logger;

    public ClinicalSummaryUpdatedConsumer(
        IServiceScopeFactory scopeFactory,
        IOptions<RabbitMqOptions> options,
        ILogger<ClinicalSummaryUpdatedConsumer> logger)
    {
        _scopeFactory = scopeFactory;
        _options = options.Value;
        _logger = logger;
    }

    protected override async Task ExecuteAsync(CancellationToken stoppingToken)
    {
        if (!_options.Enabled)
        {
            _logger.LogInformation("RabbitMQ ClinicalSummaryUpdatedConsumer is disabled by configuration.");
            return;
        }

        while (!stoppingToken.IsCancellationRequested)
        {
            try
            {
                await ConsumeLoopAsync(stoppingToken);
            }
            catch (OperationCanceledException) when (stoppingToken.IsCancellationRequested)
            {
                break;
            }
            catch (Exception ex)
            {
                _logger.LogWarning(ex, "RabbitMQ consumer disconnected. Reconnecting in 3s...");
                await Task.Delay(TimeSpan.FromSeconds(3), stoppingToken);
            }
        }
    }

    private async Task ConsumeLoopAsync(CancellationToken stoppingToken)
    {
        var factory = new ConnectionFactory
        {
            HostName = _options.Host,
            Port = _options.Port,
            UserName = _options.Username,
            Password = _options.Password
        };

        await using var connection = await factory.CreateConnectionAsync(stoppingToken);
        await using var channel = await connection.CreateChannelAsync(cancellationToken: stoppingToken);

        await channel.ExchangeDeclareAsync(
            exchange: _options.ExchangeName,
            type: ExchangeType.Topic,
            durable: true,
            autoDelete: false,
            cancellationToken: stoppingToken);

        await channel.QueueDeclareAsync(
            queue: DlqName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            cancellationToken: stoppingToken);

        var queueArgs = new Dictionary<string, object?>
        {
            ["x-dead-letter-exchange"] = "",
            ["x-dead-letter-routing-key"] = DlqName
        };

        await channel.QueueDeclareAsync(
            queue: QueueName,
            durable: true,
            exclusive: false,
            autoDelete: false,
            arguments: queueArgs,
            cancellationToken: stoppingToken);

        await channel.QueueBindAsync(
            queue: QueueName,
            exchange: _options.ExchangeName,
            routingKey: RoutingKey,
            cancellationToken: stoppingToken);

        await channel.BasicQosAsync(prefetchSize: 0, prefetchCount: 10, global: false, cancellationToken: stoppingToken);

        var consumer = new AsyncEventingBasicConsumer(channel);
        consumer.ReceivedAsync += async (_, eventArgs) =>
        {
            var body = Encoding.UTF8.GetString(eventArgs.Body.ToArray());
            var handled = await ProcessMessageWithRetryAsync(body, stoppingToken);

            if (handled)
            {
                await channel.BasicAckAsync(eventArgs.DeliveryTag, multiple: false, cancellationToken: stoppingToken);
            }
            else
            {
                await channel.BasicNackAsync(eventArgs.DeliveryTag, multiple: false, requeue: false, cancellationToken: stoppingToken);
            }
        };

        await channel.BasicConsumeAsync(
            queue: QueueName,
            autoAck: false,
            consumer: consumer,
            cancellationToken: stoppingToken);

        _logger.LogInformation("Listening for {RoutingKey} on queue {QueueName}.", RoutingKey, QueueName);

        await Task.Delay(Timeout.Infinite, stoppingToken);
    }

    private async Task<bool> ProcessMessageWithRetryAsync(string rawBody, CancellationToken cancellationToken)
    {
        IntegrationEventEnvelope? envelope;
        ClinicalSummaryUpdatedPayload? payload;
        try
        {
            envelope = JsonSerializer.Deserialize<IntegrationEventEnvelope>(rawBody, JsonOptions);
            payload = envelope is not null
                ? JsonSerializer.Deserialize<ClinicalSummaryUpdatedPayload>(envelope.Payload.GetRawText(), JsonOptions)
                : null;
        }
        catch (JsonException ex)
        {
            _logger.LogError(ex, "Invalid JSON payload on {QueueName}. Routing to DLQ.", QueueName);
            return false;
        }

        if (envelope is null || payload is null || envelope.EventId == Guid.Empty || payload.PatientId == Guid.Empty)
        {
            _logger.LogError("Malformed event envelope on {QueueName}. Routing to DLQ.", QueueName);
            return false;
        }

        for (var attempt = 1; attempt <= MaxRetries; attempt++)
        {
            try
            {
                using var scope = _scopeFactory.CreateScope();
                var inboxStore = scope.ServiceProvider.GetRequiredService<IInboxStore>();
                var unitOfWork = scope.ServiceProvider.GetRequiredService<IUnitOfWork>();
                var handler = scope.ServiceProvider.GetRequiredService<ICommandHandler<EvaluatePatientAlertsCommand, EvaluatePatientAlertsResult>>();

                if (await inboxStore.HasBeenProcessedAsync(envelope.EventId, cancellationToken))
                {
                    _logger.LogInformation(
                        "Skipping duplicate event {EventId} ({EventType}). CorrelationId: {CorrelationId}",
                        envelope.EventId,
                        envelope.EventType,
                        envelope.CorrelationId);
                    return true;
                }

                await inboxStore.MarkAsProcessedAsync(envelope.EventId, envelope.EventType, cancellationToken);

                var result = await handler.HandleAsync(
                    new EvaluatePatientAlertsCommand(payload.PatientId, envelope.CorrelationId),
                    cancellationToken);

                if (result.AlertsCreated == 0)
                {
                    await unitOfWork.SaveChangesAsync(cancellationToken);
                }

                _logger.LogInformation(
                    "Processed {EventType} ({EventId}) for patient {PatientId}. Alerts created: {Count}. CorrelationId: {CorrelationId}",
                    envelope.EventType,
                    envelope.EventId,
                    payload.PatientId,
                    result.AlertsCreated,
                    envelope.CorrelationId);

                return true;
            }
            catch (Exception ex) when (attempt < MaxRetries && !cancellationToken.IsCancellationRequested)
            {
                var delayMs = attempt * 300;
                _logger.LogWarning(
                    ex,
                    "Attempt {Attempt}/{MaxRetries} failed for event {EventId}. Retrying in {DelayMs}ms. CorrelationId: {CorrelationId}",
                    attempt,
                    MaxRetries,
                    envelope.EventId,
                    delayMs,
                    envelope.CorrelationId);
                await Task.Delay(delayMs, cancellationToken);
            }
            catch (Exception ex)
            {
                _logger.LogError(
                    ex,
                    "Event {EventId} failed after {MaxRetries} attempts. Sending to DLQ. CorrelationId: {CorrelationId}",
                    envelope.EventId,
                    MaxRetries,
                    envelope.CorrelationId);
                return false;
            }
        }

        return false;
    }

    private sealed class ClinicalSummaryUpdatedPayload
    {
        [JsonPropertyName("patientId")]
        public Guid PatientId { get; set; }
    }
}
