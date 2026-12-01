using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Events;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.ValueObjects;

namespace SaludConecta.Alerts.Application.Commands;

public sealed record ReviewAlertCommand(
    Guid AlertId,
    Guid ReviewerId,
    string ReviewerRole,
    ReviewDecision Decision,
    string? Observation,
    string CorrelationId);

public sealed class ReviewAlertCommandHandler : ICommandHandler<ReviewAlertCommand, AlertReview>
{
    private readonly IAlertRepository _alertRepository;
    private readonly IConsentServiceClient _consentClient;
    private readonly IIamServiceClient _iamClient;
    private readonly IOutboxWriter _outboxWriter;
    private readonly IUnitOfWork _unitOfWork;
    private readonly ILogger<ReviewAlertCommandHandler> _logger;

    public ReviewAlertCommandHandler(
        IAlertRepository alertRepository,
        IConsentServiceClient consentClient,
        IIamServiceClient iamClient,
        IOutboxWriter outboxWriter,
        IUnitOfWork unitOfWork,
        ILogger<ReviewAlertCommandHandler> logger)
    {
        _alertRepository = alertRepository;
        _consentClient = consentClient;
        _iamClient = iamClient;
        _outboxWriter = outboxWriter;
        _unitOfWork = unitOfWork;
        _logger = logger;
    }

    public async Task<AlertReview> HandleAsync(
        ReviewAlertCommand command,
        CancellationToken cancellationToken = default)
    {
        // Validate observation first so invalid requests fail fast with 400
        var observation = new ReviewObservation(command.Observation);

        var alert = await _alertRepository.GetByIdAsync(command.AlertId, cancellationToken)
            ?? throw new NotFoundException($"No se encontró la alerta {command.AlertId}.");

        var requiredCategories = alert.GetRequiredClinicalCategories();
        if (requiredCategories.Count == 0)
        {
            requiredCategories = [ClinicalCategory.Allergies];
        }

        var grants = new List<(ClinicalCategory Category, AuthorizationCheckResult Grant)>();
        foreach (var category in requiredCategories)
        {
            var check = await _consentClient.CheckAuthorizationAsync(
                command.ReviewerId,
                command.ReviewerRole,
                alert.PatientId,
                category,
                command.CorrelationId,
                cancellationToken);

            if (!check.IsGranted)
            {
                _logger.LogWarning(
                    "Actor {ActorId} denied review on alert {AlertId} for patient {PatientId}. CorrelationId: {CorrelationId}",
                    command.ReviewerId,
                    alert.AlertId,
                    alert.PatientId,
                    command.CorrelationId);
                throw new ForbiddenException("No cuenta con autorización vigente para revisar esta alerta.");
            }

            grants.Add((category, check));
        }

        var primary = grants[0];
        await _consentClient.RecordAccessAsync(
            new RecordAccessInput(
                ActorId: command.ReviewerId,
                Role: command.ReviewerRole,
                PatientId: alert.PatientId,
                Category: primary.Category,
                ResourceDescription: "Registro de revisión de alerta clínica",
                ResourceIds: [alert.AlertId.ToString("D")],
                LegalBasis: primary.Grant.LegalBasis ?? "CONSENT",
                ConsentId: primary.Grant.ConsentId,
                EmergencyAccessId: primary.Grant.EmergencyAccessId),
            command.CorrelationId,
            cancellationToken);

        var reviewerFullName = await _iamClient.GetUserFullNameAsync(
            command.ReviewerId,
            command.CorrelationId,
            cancellationToken);

        var review = alert.AddReview(
            command.ReviewerId,
            reviewerFullName,
            command.Decision,
            observation);

        foreach (var domainEvent in alert.DomainEvents)
        {
            if (domainEvent is AlertReviewedDomainEvent reviewedEvent)
            {
                await _outboxWriter.EnqueueAsync(
                    eventType: "AlertReviewedEvent",
                    routingKey: "alert-reviewed",
                    version: 1,
                    correlationId: command.CorrelationId,
                    payload: new
                    {
                        alertId = reviewedEvent.AlertId,
                        reviewId = reviewedEvent.ReviewId,
                        decision = ToContractDecision(reviewedEvent.Decision)
                    },
                    cancellationToken: cancellationToken);
            }
        }

        alert.ClearDomainEvents();

        await _unitOfWork.SaveChangesAsync(cancellationToken);

        _logger.LogInformation(
            "Actor {ActorId} recorded review {ReviewId} ({Decision}) on alert {AlertId}. CorrelationId: {CorrelationId}",
            command.ReviewerId,
            review.ReviewId,
            review.Decision,
            alert.AlertId,
            command.CorrelationId);

        return review;
    }

    public static string ToContractDecision(ReviewDecision decision) => decision switch
    {
        ReviewDecision.Confirmed => "CONFIRMED",
        ReviewDecision.Dismissed => "DISMISSED",
        ReviewDecision.NeedsFollowUp => "NEEDS_FOLLOW_UP",
        _ => "DISMISSED"
    };
}
