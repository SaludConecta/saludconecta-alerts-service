using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Rules;

public sealed class CriticalObservationResultRule : IInconsistencyRule
{
    private static readonly HashSet<string> CriticalInterpretations = new(StringComparer.OrdinalIgnoreCase)
    {
        "CRITICAL",
        "LL",
        "HH",
        "AA",
        "CRIT"
    };

    public string RuleId => "R4";
    public int Version => 1;
    public string Description => "Resultado de laboratorio fuera de rango crítico";
    public AlertPriority Priority => AlertPriority.High;

    public IReadOnlyCollection<RuleDetection> Evaluate(
        Guid patientId,
        IReadOnlyCollection<NormalizedClinicalResource> resources)
    {
        var detections = new List<RuleDetection>();

        foreach (var observation in resources.Where(r => r.ResourceType == "Observation"))
        {
            var hasCriticalInterpretation = !string.IsNullOrWhiteSpace(observation.Interpretation)
                && CriticalInterpretations.Contains(observation.Interpretation.Trim());

            var isOutOfReferenceRange = observation.NumericValue.HasValue
                && ((observation.ReferenceLow.HasValue && observation.NumericValue.Value < observation.ReferenceLow.Value)
                    || (observation.ReferenceHigh.HasValue && observation.NumericValue.Value > observation.ReferenceHigh.Value));

            if (hasCriticalInterpretation || isOutOfReferenceRange)
            {
                detections.Add(new RuleDetection(
                    "Resultado de laboratorio fuera de rango crítico",
                    [EvidenceReference.CreateDetached(observation.ResourceId, observation.ResourceType, observation.VersionId)]));
            }
        }

        return detections;
    }
}
