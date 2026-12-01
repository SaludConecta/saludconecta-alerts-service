using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Application.Ports;

public sealed record AuthorizationCheckResult(
    bool IsGranted,
    string? LegalBasis,
    Guid? ConsentId,
    Guid? EmergencyAccessId,
    IReadOnlyCollection<ClinicalCategory> AllowedCategories,
    string? DenialReason);

public sealed record RecordAccessInput(
    Guid ActorId,
    string Role,
    Guid PatientId,
    ClinicalCategory Category,
    string ResourceDescription,
    IReadOnlyCollection<string> ResourceIds,
    string LegalBasis,
    Guid? ConsentId,
    Guid? EmergencyAccessId);

public interface IConsentServiceClient
{
    Task<AuthorizationCheckResult> CheckAuthorizationAsync(
        Guid actorId,
        string role,
        Guid patientId,
        ClinicalCategory category,
        string correlationId,
        CancellationToken cancellationToken = default);

    Task<Guid> RecordAccessAsync(
        RecordAccessInput input,
        string correlationId,
        CancellationToken cancellationToken = default);
}
