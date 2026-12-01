using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;

namespace SaludConecta.Alerts.Domain.Rules;

public sealed class AllergyActiveMedicationRule : IInconsistencyRule
{
    public string RuleId => "R1";
    public int Version => 1;
    public string Description => "Alergia registrada a una sustancia presente en un medicamento activo";
    public AlertPriority Priority => AlertPriority.High;

    public IReadOnlyCollection<RuleDetection> Evaluate(
        Guid patientId,
        IReadOnlyCollection<NormalizedClinicalResource> resources)
    {
        var activeAllergies = resources
            .Where(r => r.ResourceType == "AllergyIntolerance"
                        && IsActiveAllergy(r.ClinicalStatus)
                        && !string.IsNullOrWhiteSpace(r.Code))
            .ToList();

        var activeMedications = resources
            .Where(r => r.ResourceType == "MedicationStatement"
                        && IsActiveStatus(r.Status))
            .ToList();

        var detections = new List<RuleDetection>();

        foreach (var allergy in activeAllergies)
        {
            var allergyCode = allergy.Code!.Trim();

            foreach (var medication in activeMedications)
            {
                var matchesIngredient = medication.IngredientCodes
                    .Any(code => string.Equals(code.Trim(), allergyCode, StringComparison.OrdinalIgnoreCase));

                var matchesDirectCode = medication.IngredientCodes.Count == 0
                    && !string.IsNullOrWhiteSpace(medication.Code)
                    && string.Equals(medication.Code.Trim(), allergyCode, StringComparison.OrdinalIgnoreCase);

                if (matchesIngredient || matchesDirectCode)
                {
                    detections.Add(new RuleDetection(
                        "Posible alergia a medicamento activo",
                        [
                            EvidenceReference.CreateDetached(allergy.ResourceId, allergy.ResourceType, allergy.VersionId),
                            EvidenceReference.CreateDetached(medication.ResourceId, medication.ResourceType, medication.VersionId)
                        ]));
                }
            }
        }

        return detections;
    }

    private static bool IsActiveAllergy(string? clinicalStatus)
        => string.IsNullOrWhiteSpace(clinicalStatus)
           || string.Equals(clinicalStatus.Trim(), "active", StringComparison.OrdinalIgnoreCase);

    private static bool IsActiveStatus(string? status)
        => string.Equals(status?.Trim(), "active", StringComparison.OrdinalIgnoreCase);
}
