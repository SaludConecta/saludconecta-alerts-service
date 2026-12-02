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

public sealed record ProvenanceResource(
    [property: JsonPropertyName("sourceId")] string SourceId,
    [property: JsonPropertyName("establishmentId")] string? EstablishmentId,
    [property: JsonPropertyName("establishmentName")] string EstablishmentName,
    [property: JsonPropertyName("recordedAt")] DateTimeOffset? RecordedAt,
    [property: JsonPropertyName("author")] string? Author,
    [property: JsonPropertyName("validationStatus")] string? ValidationStatus);

public sealed record AlertEvidenceItemResource(
    [property: JsonPropertyName("resourceId")] Guid ResourceId,
    [property: JsonPropertyName("resourceType")] string ResourceType,
    [property: JsonPropertyName("display")] string Display,
    [property: JsonPropertyName("value")] string? Value,
    [property: JsonPropertyName("date")] DateTimeOffset? Date,
    [property: JsonPropertyName("provenance")] ProvenanceResource Provenance);

public sealed record CreateReviewResource(
    [property: JsonPropertyName("decision")] string? Decision,
    [property: JsonPropertyName("observation")] string? Observation);

public sealed record ReviewerResource(
    [property: JsonPropertyName("id")] Guid Id,
    [property: JsonPropertyName("fullName")] string FullName);

public sealed record AlertReviewResource(
    [property: JsonPropertyName("reviewId")] Guid ReviewId,
    [property: JsonPropertyName("decision")] string Decision,
    [property: JsonPropertyName("observation")] string Observation,
    [property: JsonPropertyName("reviewer")] ReviewerResource Reviewer,
    [property: JsonPropertyName("reviewedAt")] DateTimeOffset ReviewedAt);
