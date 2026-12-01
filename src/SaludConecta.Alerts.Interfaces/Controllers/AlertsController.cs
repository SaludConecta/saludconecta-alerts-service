using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.AspNetCore.Mvc;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Queries;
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

    public AlertsController(
        IQueryHandler<GetPatientAlertsQuery, GetPatientAlertsResult> getPatientAlertsHandler)
    {
        _getPatientAlertsHandler = getPatientAlertsHandler;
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
}
