using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Commands;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Application.Queries;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Interfaces.Assemblers;
using SaludConecta.Alerts.Interfaces.Middlewares;
using SaludConecta.Alerts.Interfaces.Resources;

namespace SaludConecta.Alerts.Interfaces.Controllers;

[ApiController]
[Authorize(Policy = "ProfessionalOnly")]
public sealed class AlertsController : ControllerBase
{
    private readonly IQueryHandler<GetPatientAlertsQuery, GetPatientAlertsResult> _getPatientAlertsHandler;
    private readonly IQueryHandler<GetAlertDetailQuery, Alert> _getAlertDetailHandler;
    private readonly IQueryHandler<GetAlertEvidenceQuery, IReadOnlyList<ClinicalEvidenceItemDto>> _getAlertEvidenceHandler;
    private readonly ICommandHandler<ReviewAlertCommand, AlertReview> _reviewAlertHandler;
    private readonly IQueryHandler<GetAlertReviewsQuery, IReadOnlyList<AlertReview>> _getAlertReviewsHandler;

    public AlertsController(
        IQueryHandler<GetPatientAlertsQuery, GetPatientAlertsResult> getPatientAlertsHandler,
        IQueryHandler<GetAlertDetailQuery, Alert> getAlertDetailHandler,
        IQueryHandler<GetAlertEvidenceQuery, IReadOnlyList<ClinicalEvidenceItemDto>> getAlertEvidenceHandler,
        ICommandHandler<ReviewAlertCommand, AlertReview> reviewAlertHandler,
        IQueryHandler<GetAlertReviewsQuery, IReadOnlyList<AlertReview>> getAlertReviewsHandler)
    {
        _getPatientAlertsHandler = getPatientAlertsHandler;
        _getAlertDetailHandler = getAlertDetailHandler;
        _getAlertEvidenceHandler = getAlertEvidenceHandler;
        _reviewAlertHandler = reviewAlertHandler;
        _getAlertReviewsHandler = getAlertReviewsHandler;
    }

    [HttpGet("/api/v1/patients/{patientId:guid}/alerts")]
    [ProducesResponseType(typeof(AlertListResource), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    public async Task<ActionResult<AlertListResource>> GetPatientAlertsAsync(
        [FromRoute] Guid patientId,
        [FromQuery] string? priority = null,
        [FromQuery] string? status = null,
        CancellationToken cancellationToken = default)
    {
        var parsedPriority = ParsePriority(priority);
        var parsedStatus = ParseStatus(status);
        var (actorId, actorRole) = GetActorClaims();
        var correlationId = GetCorrelationId();

        var result = await _getPatientAlertsHandler.HandleAsync(
            new GetPatientAlertsQuery(
                PatientId: patientId,
                ActorId: actorId,
                ActorRole: actorRole,
                Priority: parsedPriority,
                Status: parsedStatus,
                CorrelationId: correlationId),
            cancellationToken);

        return Ok(AlertAssembler.ToListResource(result));
    }

    [HttpGet("/api/v1/alerts/{alertId:guid}")]
    [ProducesResponseType(typeof(AlertResource), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlertResource>> GetAlertDetailAsync(
        [FromRoute] Guid alertId,
        CancellationToken cancellationToken = default)
    {
        var (actorId, actorRole) = GetActorClaims();
        var correlationId = GetCorrelationId();

        var alert = await _getAlertDetailHandler.HandleAsync(
            new GetAlertDetailQuery(alertId, actorId, actorRole, correlationId),
            cancellationToken);

        return Ok(AlertAssembler.ToResource(alert));
    }

    [HttpGet("/api/v1/alerts/{alertId:guid}/evidence")]
    [ProducesResponseType(typeof(IReadOnlyList<AlertEvidenceItemResource>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AlertEvidenceItemResource>>> GetAlertEvidenceAsync(
        [FromRoute] Guid alertId,
        CancellationToken cancellationToken = default)
    {
        var (actorId, actorRole) = GetActorClaims();
        var correlationId = GetCorrelationId();

        var evidence = await _getAlertEvidenceHandler.HandleAsync(
            new GetAlertEvidenceQuery(alertId, actorId, actorRole, correlationId),
            cancellationToken);

        return Ok(AlertAssembler.ToEvidenceResources(evidence));
    }

    [HttpPost("/api/v1/alerts/{alertId:guid}/reviews")]
    [ProducesResponseType(typeof(AlertReviewResource), StatusCodes.Status201Created)]
    [ProducesResponseType(StatusCodes.Status400BadRequest)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<AlertReviewResource>> CreateAlertReviewAsync(
        [FromRoute] Guid alertId,
        [FromBody] CreateReviewResource? body,
        CancellationToken cancellationToken = default)
    {
        if (body is null)
        {
            throw new DomainValidationException("El cuerpo de la solicitud es obligatorio.");
        }

        var decision = ParseDecision(body.Decision);
        var (actorId, actorRole) = GetActorClaims();
        var correlationId = GetCorrelationId();

        var review = await _reviewAlertHandler.HandleAsync(
            new ReviewAlertCommand(
                AlertId: alertId,
                ReviewerId: actorId,
                ReviewerRole: actorRole,
                Decision: decision,
                Observation: body.Observation,
                CorrelationId: correlationId),
            cancellationToken);

        var resource = AlertAssembler.ToReviewResource(review);
        return Created($"/api/v1/alerts/{alertId:D}/reviews", resource);
    }

    [HttpGet("/api/v1/alerts/{alertId:guid}/reviews")]
    [ProducesResponseType(typeof(IReadOnlyList<AlertReviewResource>), StatusCodes.Status200OK)]
    [ProducesResponseType(StatusCodes.Status401Unauthorized)]
    [ProducesResponseType(StatusCodes.Status403Forbidden)]
    [ProducesResponseType(StatusCodes.Status404NotFound)]
    public async Task<ActionResult<IReadOnlyList<AlertReviewResource>>> GetAlertReviewsAsync(
        [FromRoute] Guid alertId,
        CancellationToken cancellationToken = default)
    {
        var (actorId, actorRole) = GetActorClaims();
        var correlationId = GetCorrelationId();

        var reviews = await _getAlertReviewsHandler.HandleAsync(
            new GetAlertReviewsQuery(alertId, actorId, actorRole, correlationId),
            cancellationToken);

        return Ok(reviews.Select(AlertAssembler.ToReviewResource).ToList());
    }

    private (Guid ActorId, string Role) GetActorClaims()
    {
        var sub = User.FindFirstValue("sub") ?? User.FindFirstValue(ClaimTypes.NameIdentifier);
        var role = User.FindFirstValue("role") ?? User.FindFirstValue(ClaimTypes.Role) ?? string.Empty;

        if (!Guid.TryParse(sub, out var actorId))
        {
            throw new ForbiddenException("Token inválido: falta el identificador del actor.");
        }

        return (actorId, role);
    }

    private string GetCorrelationId()
    {
        return HttpContext.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var value)
            ? value?.ToString() ?? Guid.NewGuid().ToString("D")
            : Guid.NewGuid().ToString("D");
    }

    private static AlertPriority? ParsePriority(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim().ToUpperInvariant() switch
        {
            "HIGH" => AlertPriority.High,
            "MEDIUM" => AlertPriority.Medium,
            "LOW" => AlertPriority.Low,
            _ => throw new DomainValidationException(
                "Prioridad inválida. Valores permitidos: HIGH, MEDIUM, LOW.",
                new Dictionary<string, string[]>
                {
                    ["priority"] = ["Valores permitidos: HIGH, MEDIUM, LOW."]
                })
        };
    }

    private static AlertStatus? ParseStatus(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
            return null;

        return value.Trim().ToUpperInvariant() switch
        {
            "NEW" => AlertStatus.New,
            "REVIEWED" => AlertStatus.Reviewed,
            _ => throw new DomainValidationException(
                "Estado inválido. Valores permitidos: NEW, REVIEWED.",
                new Dictionary<string, string[]>
                {
                    ["status"] = ["Valores permitidos: NEW, REVIEWED."]
                })
        };
    }

    private static ReviewDecision ParseDecision(string? value)
    {
        if (string.IsNullOrWhiteSpace(value))
        {
            throw new DomainValidationException(
                "La decisión es obligatoria.",
                new Dictionary<string, string[]>
                {
                    ["decision"] = ["Valores permitidos: CONFIRMED, DISMISSED, NEEDS_FOLLOW_UP."]
                });
        }

        return value.Trim().ToUpperInvariant() switch
        {
            "CONFIRMED" => ReviewDecision.Confirmed,
            "DISMISSED" => ReviewDecision.Dismissed,
            "NEEDS_FOLLOW_UP" => ReviewDecision.NeedsFollowUp,
            _ => throw new DomainValidationException(
                "Decisión inválida. Valores permitidos: CONFIRMED, DISMISSED, NEEDS_FOLLOW_UP.",
                new Dictionary<string, string[]>
                {
                    ["decision"] = ["Valores permitidos: CONFIRMED, DISMISSED, NEEDS_FOLLOW_UP."]
                })
        };
    }
}
