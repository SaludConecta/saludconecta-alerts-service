namespace SaludConecta.Alerts.Application.Ports;

public sealed record ProvenanceDto(
    string SourceId,
    string? EstablishmentId,
    string EstablishmentName,
    DateTimeOffset? RecordedAt,
    string? Author,
    string? ValidationStatus);

public sealed record ClinicalEvidenceItemDto(
    Guid ResourceId,
    string ResourceType,
    string Display,
    string? Value,
    DateTimeOffset? Date,
    ProvenanceDto Provenance);

public interface IConsultationServiceClient
{
    Task<IReadOnlyList<ClinicalEvidenceItemDto>> GetClinicalEvidenceAsync(
        Guid patientId,
        IReadOnlyCollection<Guid> resourceIds,
        string correlationId,
        CancellationToken cancellationToken = default);
}
