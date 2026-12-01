using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.ValueObjects;
using Xunit;

namespace SaludConecta.Alerts.UnitTests.Domain;

public sealed class AlertFingerprintTests
{
    [Fact]
    public void Should_ProduceSameFingerprint_When_EvidenceOrderDiffers()
    {
        var patientId = Guid.NewGuid();
        var id1 = Guid.NewGuid();
        var id2 = Guid.NewGuid();

        var fp1 = AlertFingerprint.Compute(patientId, "R1", 1, [
            EvidenceReference.CreateDetached(id1, "AllergyIntolerance", "1"),
            EvidenceReference.CreateDetached(id2, "MedicationStatement", "2")
        ]);

        var fp2 = AlertFingerprint.Compute(patientId, "R1", 1, [
            EvidenceReference.CreateDetached(id2, "MedicationStatement", "2"),
            EvidenceReference.CreateDetached(id1, "AllergyIntolerance", "1")
        ]);

        Assert.Equal(fp1.Value, fp2.Value);
        Assert.Equal(64, fp1.Value.Length);
    }

    [Fact]
    public void Should_ProduceDifferentFingerprint_When_ResourceVersionChanges()
    {
        var patientId = Guid.NewGuid();
        var id1 = Guid.NewGuid();

        var fp1 = AlertFingerprint.Compute(patientId, "R4", 1, [
            EvidenceReference.CreateDetached(id1, "Observation", "1")
        ]);

        var fp2 = AlertFingerprint.Compute(patientId, "R4", 1, [
            EvidenceReference.CreateDetached(id1, "Observation", "2")
        ]);

        Assert.NotEqual(fp1.Value, fp2.Value);
    }
}
