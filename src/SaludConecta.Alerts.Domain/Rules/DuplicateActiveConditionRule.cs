using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Rules;

public sealed class DuplicateActiveConditionRule : IInconsistencyRule
{
    public string RuleId => "R2";
    public int Version => 1;
    public string Description => "Diagnóstico duplicado activo en dos fuentes con fechas distintas";
    public AlertPriority Priority => AlertPriority.Low;

    public IReadOnlyCollection<RuleDetection> Evaluate(
        Guid patientId,
        IReadOnlyCollection<NormalizedClinicalResource> resources)
    {
        var activeConditions = resources
            .Where(r => r.ResourceType == "Condition"
                        && string.Equals(r.ClinicalStatus?.Trim(), "active", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(r.Code))
            .ToList();

        var detections = new List<RuleDetection>();

        var groups = activeConditions.GroupBy(c => (
            Code: c.Code!.Trim().ToUpperInvariant(),
            System: (c.System ?? string.Empty).Trim().ToUpperInvariant()));

        foreach (var group in groups)
        {
            var items = group.ToList();
            var distinctSources = items
                .Select(i => i.SourceId.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if (distinctSources < 2)
                continue;

            var distinctDates = items
                .Select(ExtractDateKey)
                .Where(d => !string.IsNullOrWhiteSpace(d))
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if (distinctDates < 2)
                continue;

            var evidence = items
                .Select(i => EvidenceReference.CreateDetached(i.ResourceId, i.ResourceType, i.VersionId))
                .ToList();

            detections.Add(new RuleDetection(
                "Posible diagnóstico duplicado en múltiples fuentes",
                evidence));
        }

        return detections;
    }

    private static string? ExtractDateKey(NormalizedClinicalResource condition)
    {
        if (!string.IsNullOrWhiteSpace(condition.OnsetDate))
            return condition.OnsetDate.Trim().Length >= 10
                ? condition.OnsetDate.Trim()[..10]
                : condition.OnsetDate.Trim();

        return condition.RecordedAt?.UtcDateTime.ToString("yyyy-MM-dd");
    }
}
