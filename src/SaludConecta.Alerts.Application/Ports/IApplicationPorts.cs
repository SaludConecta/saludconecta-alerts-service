using SaludConecta.Alerts.Domain.Rules;

namespace SaludConecta.Alerts.Application.Ports;

public interface IIntegrationServiceClient
{
    Task<IReadOnlyCollection<NormalizedClinicalResource>> GetIntegratedResourcesAsync(
        Guid patientId,
        string correlationId,
        CancellationToken cancellationToken = default);
}

public interface IOutboxWriter
{
    Task EnqueueAsync(
        string eventType,
        string routingKey,
        int version,
        string correlationId,
        object payload,
        CancellationToken cancellationToken = default);
}

public interface IInboxStore
{
    Task<bool> HasBeenProcessedAsync(Guid eventId, CancellationToken cancellationToken = default);
    Task MarkAsProcessedAsync(Guid eventId, string eventType, CancellationToken cancellationToken = default);
}

public interface ICorrelationContext
{
    string CorrelationId { get; }
}
