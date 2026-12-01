using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Application.Queries;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.ValueObjects;
using Xunit;

namespace SaludConecta.Alerts.UnitTests.Application;

public sealed class AlertDetailAndEvidenceQueryHandlerTests
{
    private readonly Guid _patientId = Guid.NewGuid();
    private readonly Guid _actorId = Guid.NewGuid();

    [Fact]
    public async Task Should_ReturnEvidenceAndRecordAccess_When_AuthorizedForAllRequiredCategories()
    {
        var allergyId = Guid.NewGuid();
        var medId = Guid.NewGuid();
        var alert = Alert.Create(
            _patientId,
            new RuleReference("R1", 1, "Alergia a medicamento activo"),
            AlertPriority.High,
            "Posible alergia a medicamento activo",
            [
                EvidenceReference.CreateDetached(allergyId, "AllergyIntolerance", "1"),
                EvidenceReference.CreateDetached(medId, "MedicationStatement", "1")
            ]);

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo.Setup(r => r.GetByIdAsync(alert.AlertId, It.IsAny<CancellationToken>())).ReturnsAsync(alert);

        var consentClient = new Mock<IConsentServiceClient>();
        consentClient
            .Setup(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, It.IsAny<ClinicalCategory>(), "corr-ev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(true, "CONSENT", Guid.NewGuid(), null, [ClinicalCategory.Allergies, ClinicalCategory.Medications], null));
        consentClient
            .Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), "corr-ev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var consultationClient = new Mock<IConsultationServiceClient>();
        consultationClient
            .Setup(c => c.GetClinicalEvidenceAsync(_patientId, It.Is<IReadOnlyCollection<Guid>>(ids => ids.Contains(allergyId) && ids.Contains(medId)), "corr-ev", It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ClinicalEvidenceItemDto(allergyId, "AllergyIntolerance", "Penicilina", "HIGH", DateTimeOffset.UtcNow, new ProvenanceDto("fuente-a", "est-1", "C.S. Santa Rosa", DateTimeOffset.UtcNow, "Dr. Luis", "VALIDATED")),
                new ClinicalEvidenceItemDto(medId, "MedicationStatement", "Amoxicilina 500mg", "ACTIVE", DateTimeOffset.UtcNow, new ProvenanceDto("fuente-b", "est-2", "Hospital Regional", DateTimeOffset.UtcNow, "Dra. Ana", "VALIDATED"))
            ]);

        var handler = new GetAlertEvidenceQueryHandler(
            alertRepo.Object,
            consentClient.Object,
            consultationClient.Object,
            NullLogger<GetAlertEvidenceQueryHandler>.Instance);

        var evidence = await handler.HandleAsync(new GetAlertEvidenceQuery(alert.AlertId, _actorId, "PROFESSIONAL", "corr-ev"));

        Assert.Equal(2, evidence.Count);
        consentClient.Verify(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, ClinicalCategory.Allergies, "corr-ev", It.IsAny<CancellationToken>()), Times.Once);
        consentClient.Verify(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, ClinicalCategory.Medications, "corr-ev", It.IsAny<CancellationToken>()), Times.Once);
        consentClient.Verify(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), "corr-ev", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Should_ThrowForbidden_When_OneRequiredCategoryIsDenied()
    {
        var alert = Alert.Create(
            _patientId,
            new RuleReference("R1", 1, "Alergia a medicamento activo"),
            AlertPriority.High,
            "Posible alergia a medicamento activo",
            [
                EvidenceReference.CreateDetached(Guid.NewGuid(), "AllergyIntolerance", "1"),
                EvidenceReference.CreateDetached(Guid.NewGuid(), "MedicationStatement", "1")
            ]);

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo.Setup(r => r.GetByIdAsync(alert.AlertId, It.IsAny<CancellationToken>())).ReturnsAsync(alert);

        var consentClient = new Mock<IConsentServiceClient>();
        consentClient
            .Setup(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, ClinicalCategory.Allergies, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(true, "CONSENT", Guid.NewGuid(), null, [ClinicalCategory.Allergies], null));
        consentClient
            .Setup(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, ClinicalCategory.Medications, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(false, null, null, null, [], "OUT_OF_SCOPE"));

        var consultationClient = new Mock<IConsultationServiceClient>();

        var handler = new GetAlertEvidenceQueryHandler(
            alertRepo.Object,
            consentClient.Object,
            consultationClient.Object,
            NullLogger<GetAlertEvidenceQueryHandler>.Instance);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.HandleAsync(new GetAlertEvidenceQuery(alert.AlertId, _actorId, "PROFESSIONAL", "corr-denied")));

        consultationClient.Verify(c => c.GetClinicalEvidenceAsync(It.IsAny<Guid>(), It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Should_ThrowNotFound_When_AlertDoesNotExist()
    {
        var alertRepo = new Mock<IAlertRepository>();
        alertRepo.Setup(r => r.GetByIdAsync(It.IsAny<Guid>(), It.IsAny<CancellationToken>())).ReturnsAsync((Alert?)null);

        var handler = new GetAlertDetailQueryHandler(
            alertRepo.Object,
            new Mock<IConsentServiceClient>().Object,
            NullLogger<GetAlertDetailQueryHandler>.Instance);

        await Assert.ThrowsAsync<NotFoundException>(() =>
            handler.HandleAsync(new GetAlertDetailQuery(Guid.NewGuid(), _actorId, "PROFESSIONAL", "corr-404")));
    }
}
