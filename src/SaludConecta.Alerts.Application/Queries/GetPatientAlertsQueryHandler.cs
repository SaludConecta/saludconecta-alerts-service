using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Repositories;

namespace SaludConecta.Alerts.Application.Queries;

public sealed record GetPatientAlertsQuery(
    Guid PatientId,
    Guid ActorId,
    string ActorRole,
    AlertPriority? Priority,
    AlertStatus? Status,
    string CorrelationId);

public sealed record GetPatientAlertsResult(
    IReadOnlyList<Alert> Items,
    string? Message);

public sealed class GetPatientAlertsQueryHandler
    : IQueryHandler<GetPatientAlertsQuery, GetPatientAlertsResult>
{
    public const string NoAlertsMessage =
        "No se detectaron alertas con las reglas actuales. Esto no descarta riesgos clínicos.";

    private static readonly ClinicalCategory[] AlertClinicalCategories =
    [
        ClinicalCategory.Allergies,
        ClinicalCategory.Conditions,
        ClinicalCategory.Medications,
        ClinicalCategory.Observations
    ];

    private readonly IAlertRepository _alertRepository;
    private readonly IConsentServiceClient _consentClient;
    private readonly ILogger<GetPatientAlertsQueryHandler> _logger;

    public GetPatientAlertsQueryHandler(
        IAlertRepository alertRepository,
        IConsentServiceClient consentClient,
        ILogger<GetPatientAlertsQueryHandler> logger)
    {
        _alertRepository = alertRepository;
        _consentClient = consentClient;
        _logger = logger;
    }

    public async Task<GetPatientAlertsResult> HandleAsync(
        GetPatientAlertsQuery query,
        CancellationToken cancellationToken = default)
    {
        var authorizedCategories = new HashSet<ClinicalCategory>();
        AuthorizationCheckResult? primaryGrant = null;
        ClinicalCategory primaryCategory = ClinicalCategory.Allergies;

        foreach (var category in AlertClinicalCategories)
        {
            var check = await _consentClient.CheckAuthorizationAsync(
                query.ActorId,
                query.ActorRole,
                query.PatientId,
                category,
                query.CorrelationId,
                cancellationToken);

            if (check.IsGranted)
            {
                authorizedCategories.Add(category);
                foreach (var allowed in check.AllowedCategories)
                {
                    authorizedCategories.Add(allowed);
                }

                if (primaryGrant is null)
                {
                    primaryGrant = check;
                    primaryCategory = category;
                }
            }
        }

        if (primaryGrant is null || authorizedCategories.Count == 0)
        {
            _logger.LogWarning(
                "Actor {ActorId} denied access to alerts of patient {PatientId}. CorrelationId: {CorrelationId}",
                query.ActorId,
                query.PatientId,
                query.CorrelationId);
            throw new ForbiddenException("No cuenta con autorización vigente para consultar alertas de este paciente.");
        }

        var alerts = await _alertRepository.GetByPatientIdAsync(
            query.PatientId,
            query.Priority,
            query.Status,
            cancellationToken);

        var filteredAlerts = alerts
            .Where(a => a.GetRequiredClinicalCategories().All(c => authorizedCategories.Contains(c)))
            .OrderByDescending(a => a.Priority)
            .ThenByDescending(a => a.CreatedAt)
            .ToList();

        var resourceIds = filteredAlerts.Select(a => a.AlertId.ToString("D")).ToList();

        await _consentClient.RecordAccessAsync(
            new RecordAccessInput(
                ActorId: query.ActorId,
                Role: query.ActorRole,
                PatientId: query.PatientId,
                Category: primaryCategory,
                ResourceDescription: "Listado de alertas clínicas del paciente",
                ResourceIds: resourceIds,
                LegalBasis: primaryGrant.LegalBasis ?? "CONSENT",
                ConsentId: primaryGrant.ConsentId,
                EmergencyAccessId: primaryGrant.EmergencyAccessId),
            query.CorrelationId,
            cancellationToken);

        _logger.LogInformation(
            "Actor {ActorId} retrieved {AlertCount} alerts for patient {PatientId}. CorrelationId: {CorrelationId}",
            query.ActorId,
            filteredAlerts.Count,
            query.PatientId,
            query.CorrelationId);

        var message = filteredAlerts.Count == 0 ? NoAlertsMessage : null;
        return new GetPatientAlertsResult(filteredAlerts, message);
    }
}
