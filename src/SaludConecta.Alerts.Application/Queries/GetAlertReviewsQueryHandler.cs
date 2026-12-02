using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Repositories;

namespace SaludConecta.Alerts.Application.Queries;

public sealed record GetAlertReviewsQuery(
    Guid AlertId,
    Guid ActorId,
    string ActorRole,
    string CorrelationId);

public sealed class GetAlertReviewsQueryHandler
    : IQueryHandler<GetAlertReviewsQuery, IReadOnlyList<AlertReview>>
{
    private readonly IAlertRepository _alertRepository;
    private readonly IConsentServiceClient _consentClient;
    private readonly ILogger<GetAlertReviewsQueryHandler> _logger;

    public GetAlertReviewsQueryHandler(
        IAlertRepository alertRepository,
        IConsentServiceClient consentClient,
        ILogger<GetAlertReviewsQueryHandler> logger)
    {
        _alertRepository = alertRepository;
        _consentClient = consentClient;
        _logger = logger;
    }

    public async Task<IReadOnlyList<AlertReview>> HandleAsync(
        GetAlertReviewsQuery query,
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
                    "Actor {ActorId} denied review history access on alert {AlertId} for patient {PatientId}. CorrelationId: {CorrelationId}",
                    query.ActorId,
                    alert.AlertId,
                    alert.PatientId,
                    query.CorrelationId);
                throw new ForbiddenException("No cuenta con autorización vigente para ver las revisiones de esta alerta.");
            }

            grants.Add((category, check));
        }

        var primary = grants[0];
        await _consentClient.RecordAccessAsync(
            new RecordAccessInput(
                ActorId: query.ActorId,
                Role: query.ActorRole,
                PatientId: alert.PatientId,
                Category: primary.Category,
                ResourceDescription: "Historial de revisiones de alerta clínica",
                ResourceIds: [alert.AlertId.ToString("D")],
                LegalBasis: primary.Grant.LegalBasis ?? "CONSENT",
                ConsentId: primary.Grant.ConsentId,
                EmergencyAccessId: primary.Grant.EmergencyAccessId),
            query.CorrelationId,
            cancellationToken);

        var reviews = alert.Reviews
            .OrderByDescending(r => r.ReviewedAt)
            .ToList();

        _logger.LogInformation(
            "Actor {ActorId} retrieved {Count} reviews for alert {AlertId}. CorrelationId: {CorrelationId}",
            query.ActorId,
            reviews.Count,
            alert.AlertId,
            query.CorrelationId);

        return reviews;
    }
}
