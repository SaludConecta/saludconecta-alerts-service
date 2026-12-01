using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Rules;

public sealed record NormalizedClinicalResource(
    Guid ResourceId,
    string ResourceType,
    string SourceId,
    string FhirId,
    string VersionId,
    string? Code,
    string? System,
    string? Display,
    string? ClinicalStatus,
    string? Status,
    IReadOnlyCollection<string> IngredientCodes,
    decimal? NumericValue,
    decimal? ReferenceLow,
    decimal? ReferenceHigh,
    string? Interpretation,
    DateTimeOffset? EffectiveAt,
    DateTimeOffset? RecordedAt,
    string? OnsetDate);

public sealed record RuleDetection(
    string Title,
    IReadOnlyCollection<EvidenceReference> EvidenceReferences);

public interface IInconsistencyRule
{
    string RuleId { get; }
    int Version { get; }
    string Description { get; }
    AlertPriority Priority { get; }
    IReadOnlyCollection<RuleDetection> Evaluate(Guid patientId, IReadOnlyCollection<NormalizedClinicalResource> resources);
}
