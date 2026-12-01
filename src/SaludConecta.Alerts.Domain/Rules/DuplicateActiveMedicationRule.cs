using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Rules;

public sealed class DuplicateActiveMedicationRule : IInconsistencyRule
{
    public string RuleId => "R3";
    public int Version => 1;
    public string Description => "Medicamento activo duplicado en dos fuentes";
    public AlertPriority Priority => AlertPriority.Medium;

    public IReadOnlyCollection<RuleDetection> Evaluate(
        Guid patientId,
        IReadOnlyCollection<NormalizedClinicalResource> resources)
    {
        var activeMedications = resources
            .Where(r => r.ResourceType == "MedicationStatement"
                        && string.Equals(r.Status?.Trim(), "active", StringComparison.OrdinalIgnoreCase)
                        && !string.IsNullOrWhiteSpace(r.Code))
            .ToList();

        var detections = new List<RuleDetection>();

        var groups = activeMedications.GroupBy(m => (
            Code: m.Code!.Trim().ToUpperInvariant(),
            System: (m.System ?? string.Empty).Trim().ToUpperInvariant()));

        foreach (var group in groups)
        {
            var items = group.ToList();
            var distinctSources = items
                .Select(i => i.SourceId.Trim())
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .Count();

            if (distinctSources < 2)
                continue;

            var evidence = items
                .Select(i => EvidenceReference.CreateDetached(i.ResourceId, i.ResourceType, i.VersionId))
                .ToList();

            detections.Add(new RuleDetection(
                "Posible medicamento activo duplicado en múltiples fuentes",
                evidence));
        }

        return detections;
    }
}
