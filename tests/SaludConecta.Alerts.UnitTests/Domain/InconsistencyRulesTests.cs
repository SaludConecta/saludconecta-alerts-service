using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Rules;
using Xunit;

namespace SaludConecta.Alerts.UnitTests.Domain;

public sealed class InconsistencyRulesTests
{
    private readonly Guid _patientId = Guid.NewGuid();

    [Fact]
    public void Should_DetectHighAlert_When_R1AllergyMatchesActiveMedicationIngredient()
    {
        var rule = new AllergyActiveMedicationRule();
        var allergy = CreateResource(
            resourceType: "AllergyIntolerance",
            code: "penicillin",
            system: "urn:saludconecta:substance",
            clinicalStatus: "active");
        var medication = CreateResource(
            resourceType: "MedicationStatement",
            code: "amoxicillin-500",
            status: "active",
            ingredientCodes: ["penicillin"]);

        var detections = rule.Evaluate(_patientId, [allergy, medication]);

        var detection = Assert.Single(detections);
        Assert.Equal("R1", rule.RuleId);
        Assert.Equal(AlertPriority.High, rule.Priority);
        Assert.Equal(2, detection.EvidenceReferences.Count);
        Assert.Contains(detection.EvidenceReferences, e => e.ResourceId == allergy.ResourceId);
        Assert.Contains(detection.EvidenceReferences, e => e.ResourceId == medication.ResourceId);
    }

    [Fact]
    public void Should_NotDetectAlert_When_R1AllergyDoesNotMatchActiveMedications()
    {
        var rule = new AllergyActiveMedicationRule();
        var allergy = CreateResource(
            resourceType: "AllergyIntolerance",
            code: "penicillin",
            system: "urn:saludconecta:substance",
            clinicalStatus: "active");
        var medication = CreateResource(
            resourceType: "MedicationStatement",
            code: "metformin-850",
            status: "active",
            ingredientCodes: ["metformin"]);

        var detections = rule.Evaluate(_patientId, [allergy, medication]);

        Assert.Empty(detections);
    }

    [Fact]
    public void Should_NotDetectAlert_When_R1MedicationIsStopped()
    {
        var rule = new AllergyActiveMedicationRule();
        var allergy = CreateResource(
            resourceType: "AllergyIntolerance",
            code: "penicillin",
            clinicalStatus: "active");
        var medication = CreateResource(
            resourceType: "MedicationStatement",
            code: "amoxicillin-500",
            status: "stopped",
            ingredientCodes: ["penicillin"]);

        var detections = rule.Evaluate(_patientId, [allergy, medication]);

        Assert.Empty(detections);
    }

    [Fact]
    public void Should_DetectLowAlert_When_R2ConditionDuplicatedAcrossTwoSourcesWithDifferentDates()
    {
        var rule = new DuplicateActiveConditionRule();
        var conditionA = CreateResource(
            resourceType: "Condition",
            sourceId: "fuente-a",
            code: "E11",
            system: "http://hl7.org/fhir/sid/icd-10",
            clinicalStatus: "active",
            onsetDate: "2024-03-10");
        var conditionB = CreateResource(
            resourceType: "Condition",
            sourceId: "fuente-b",
            code: "E11",
            system: "http://hl7.org/fhir/sid/icd-10",
            clinicalStatus: "active",
            onsetDate: "2025-01-15");

        var detections = rule.Evaluate(_patientId, [conditionA, conditionB]);

        var detection = Assert.Single(detections);
        Assert.Equal("R2", rule.RuleId);
        Assert.Equal(AlertPriority.Low, rule.Priority);
        Assert.Equal(2, detection.EvidenceReferences.Count);
    }

    [Fact]
    public void Should_NotDetectAlert_When_R2ConditionHasSameDateInTwoSources()
    {
        var rule = new DuplicateActiveConditionRule();
        var conditionA = CreateResource(
            resourceType: "Condition",
            sourceId: "fuente-a",
            code: "E11",
            clinicalStatus: "active",
            onsetDate: "2024-03-10");
        var conditionB = CreateResource(
            resourceType: "Condition",
            sourceId: "fuente-b",
            code: "E11",
            clinicalStatus: "active",
            onsetDate: "2024-03-10");

        var detections = rule.Evaluate(_patientId, [conditionA, conditionB]);

        Assert.Empty(detections);
    }

    [Fact]
    public void Should_DetectMediumAlert_When_R3MedicationDuplicatedAcrossTwoSources()
    {
        var rule = new DuplicateActiveMedicationRule();
        var medA = CreateResource(
            resourceType: "MedicationStatement",
            sourceId: "fuente-a",
            code: "metformin-850",
            status: "active");
        var medB = CreateResource(
            resourceType: "MedicationStatement",
            sourceId: "fuente-b",
            code: "metformin-850",
            status: "active");

        var detections = rule.Evaluate(_patientId, [medA, medB]);

        var detection = Assert.Single(detections);
        Assert.Equal("R3", rule.RuleId);
        Assert.Equal(AlertPriority.Medium, rule.Priority);
        Assert.Equal(2, detection.EvidenceReferences.Count);
    }

    [Fact]
    public void Should_DetectHighAlert_When_R4ObservationHasCriticalInterpretation()
    {
        var rule = new CriticalObservationResultRule();
        var glucose = CreateResource(
            resourceType: "Observation",
            code: "2345-7",
            numericValue: 420m,
            referenceLow: 70m,
            referenceHigh: 110m,
            interpretation: "CRITICAL");

        var detections = rule.Evaluate(_patientId, [glucose]);

        var detection = Assert.Single(detections);
        Assert.Equal("R4", rule.RuleId);
        Assert.Equal(AlertPriority.High, rule.Priority);
        Assert.Single(detection.EvidenceReferences);
    }

    [Fact]
    public void Should_DetectHighAlert_When_R4ObservationValueExceedsReferenceRangeWithoutCriticalCode()
    {
        var rule = new CriticalObservationResultRule();
        var observation = CreateResource(
            resourceType: "Observation",
            code: "2345-7",
            numericValue: 250m,
            referenceLow: 70m,
            referenceHigh: 110m,
            interpretation: "H");

        var detections = rule.Evaluate(_patientId, [observation]);

        Assert.Single(detections);
    }

    [Fact]
    public void Should_NotDetectAlert_When_R4ObservationIsWithinReferenceRange()
    {
        var rule = new CriticalObservationResultRule();
        var observation = CreateResource(
            resourceType: "Observation",
            code: "2345-7",
            numericValue: 95m,
            referenceLow: 70m,
            referenceHigh: 110m,
            interpretation: "NORMAL");

        var detections = rule.Evaluate(_patientId, [observation]);

        Assert.Empty(detections);
    }

    private static NormalizedClinicalResource CreateResource(
        string resourceType,
        string sourceId = "fuente-a",
        string? code = null,
        string? system = null,
        string? clinicalStatus = null,
        string? status = null,
        IReadOnlyCollection<string>? ingredientCodes = null,
        decimal? numericValue = null,
        decimal? referenceLow = null,
        decimal? referenceHigh = null,
        string? interpretation = null,
        string? onsetDate = null)
    {
        return new NormalizedClinicalResource(
            ResourceId: Guid.NewGuid(),
            ResourceType: resourceType,
            SourceId: sourceId,
            FhirId: Guid.NewGuid().ToString("N")[..8],
            VersionId: "1",
            Code: code,
            System: system,
            Display: code,
            ClinicalStatus: clinicalStatus,
            Status: status,
            IngredientCodes: ingredientCodes ?? [],
            NumericValue: numericValue,
            ReferenceLow: referenceLow,
            ReferenceHigh: referenceHigh,
            Interpretation: interpretation,
            EffectiveAt: DateTimeOffset.UtcNow,
            RecordedAt: DateTimeOffset.UtcNow,
            OnsetDate: onsetDate);
    }
}
