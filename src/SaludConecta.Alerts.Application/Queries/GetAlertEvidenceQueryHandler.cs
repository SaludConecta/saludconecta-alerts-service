using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Repositories;

namespace SaludConecta.Alerts.Application.Queries;

public sealed record GetAlertEvidenceQuery(
    Guid AlertId,
    Guid ActorId,
    string ActorRole,
    string CorrelationId);

public sealed class GetAlertEvidenceQueryHandler
    : IQueryHandler<GetAlertEvidenceQuery, IReadOnlyList<ClinicalEvidenceItemDto>>
{
    private readonly IAlertRepository _alertRepository;
    private readonly IConsentServiceClient _consentClient;
    private readonly IConsultationServiceClient _consultationClient;
    private readonly ILogger<GetAlertEvidenceQueryHandler> _logger;

    public GetAlertEvidenceQueryHandler(
        IAlertRepository alertRepository,
        IConsentServiceClient consentClient,
        IConsultationServiceClient consultationClient,
        ILogger<GetAlertEvidenceQueryHandler> logger)
    {
        _alertRepository = alertRepository;
        _consentClient = consentClient;
        _consultationClient = consultationClient;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ClinicalEvidenceItemDto>> HandleAsync(
        GetAlertEvidenceQuery query,
        CancellationToken cancellationToken = default)
    {
        var alert = await _alertRepository.GetByIdAsync(query.AlertId, cancellationToken)
            ?? throw new NotFoundException($"No se encontró la alerta {query.AlertId}.");

        var requiredCategories = alert.GetRequiredClinicalCategories();
        if (requiredCategories.Count == 0)
        {
            requiredCategories = [ClinicalCategory.Allergies];
        }

        var grants = new List<(ClinicalCategory Category, AuthorizationCheckResult Grant)>();
        foreach (var category in requiredCategories)
        {
            var check = await _consentClient.CheckAuthorizationAsync(
                query.ActorId,
                query.ActorRole,
                alert.PatientId,
                category,
                query.CorrelationId,
                cancellationToken);

            if (!check.IsGranted)
            {
                _logger.LogWarning(
                    "Actor {ActorId} denied evidence access to alert {AlertId} for patient {PatientId} (category {Category}). CorrelationId: {CorrelationId}",
                    query.ActorId,
                    alert.AlertId,
                    alert.PatientId,
                    category,
                    query.CorrelationId);
                throw new ForbiddenException("No cuenta con autorización vigente para ver la evidencia de esta alerta.");
            }

            grants.Add((category, check));
        }

        var evidenceResourceIds = alert.EvidenceReferences
            .Select(e => e.ResourceId)
            .Distinct()
            .ToList();

        var evidence = await _consultationClient.GetClinicalEvidenceAsync(
            alert.PatientId,
            evidenceResourceIds,
            query.CorrelationId,
            cancellationToken);

        var primary = grants[0];
        await _consentClient.RecordAccessAsync(
            new RecordAccessInput(
                ActorId: query.ActorId,
                Role: query.ActorRole,
                PatientId: alert.PatientId,
                Category: primary.Category,
                ResourceDescription: "Evidencia clínica de alerta",
                ResourceIds: evidenceResourceIds.Select(id => id.ToString("D")).ToList(),
                LegalBasis: primary.Grant.LegalBasis ?? "CONSENT",
                ConsentId: primary.Grant.ConsentId,
                EmergencyAccessId: primary.Grant.EmergencyAccessId),
            query.CorrelationId,
            cancellationToken);

        _logger.LogInformation(
            "Actor {ActorId} accessed evidence ({Count} items) of alert {AlertId} for patient {PatientId}. CorrelationId: {CorrelationId}",
            query.ActorId,
            evidence.Count,
            alert.AlertId,
            alert.PatientId,
            query.CorrelationId);

        return evidence;
    }
}
