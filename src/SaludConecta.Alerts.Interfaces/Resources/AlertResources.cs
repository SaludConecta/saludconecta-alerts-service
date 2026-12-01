using System.Text.Json.Serialization;

namespace SaludConecta.Alerts.Interfaces.Resources;

public sealed record AlertRuleResource(
    [property: JsonPropertyName("ruleId")] string RuleId,
    [property: JsonPropertyName("version")] int Version,
    [property: JsonPropertyName("description")] string Description);

public sealed record AlertResource(
    [property: JsonPropertyName("alertId")] Guid AlertId,
    [property: JsonPropertyName("patientId")] Guid PatientId,
    [property: JsonPropertyName("rule")] AlertRuleResource Rule,
    [property: JsonPropertyName("priority")] string Priority,
    [property: JsonPropertyName("status")] string Status,
    [property: JsonPropertyName("title")] string Title,
    [property: JsonPropertyName("createdAt")] DateTimeOffset CreatedAt);

public sealed record AlertListResource(
    [property: JsonPropertyName("items")] IReadOnlyList<AlertResource> Items,
    [property: JsonPropertyName("message")] string? Message);
