using SaludConecta.Alerts.Application.Queries;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Interfaces.Resources;

namespace SaludConecta.Alerts.Interfaces.Assemblers;

public static class AlertAssembler
{
    public static AlertResource ToResource(Alert alert) => new(
        AlertId: alert.AlertId,
        PatientId: alert.PatientId,
        Rule: new AlertRuleResource(
            RuleId: alert.Rule.RuleId,
            Version: alert.Rule.Version,
            Description: alert.Rule.Description),
        Priority: ToContractPriority(alert.Priority),
        Status: ToContractStatus(alert.Status),
        Title: alert.Title,
        CreatedAt: alert.CreatedAt);

    public static AlertListResource ToListResource(GetPatientAlertsResult result) => new(
        Items: result.Items.Select(ToResource).ToList(),
        Message: result.Message);

    public static string ToContractPriority(AlertPriority priority) => priority switch
    {
        AlertPriority.High => "HIGH",
        AlertPriority.Medium => "MEDIUM",
        AlertPriority.Low => "LOW",
        _ => "LOW"
    };

    public static string ToContractStatus(AlertStatus status) => status switch
    {
        AlertStatus.New => "NEW",
        AlertStatus.Reviewed => "REVIEWED",
        _ => "NEW"
    };
}
