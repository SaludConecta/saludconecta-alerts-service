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

public sealed class GetPatientAlertsQueryHandlerTests
{
    private readonly Guid _patientId = Guid.NewGuid();
    private readonly Guid _actorId = Guid.NewGuid();

    [Fact]
    public async Task Should_ReturnAlertsOrderedByPriorityDescThenDateDesc_When_Authorized()
    {
        var t1 = DateTimeOffset.UtcNow.AddMinutes(-30);
        var t2 = DateTimeOffset.UtcNow.AddMinutes(-10);
        var t3 = DateTimeOffset.UtcNow.AddMinutes(-5);

        var lowAlert = Alert.Create(_patientId, new RuleReference("R2", 1, "Diag dup"), AlertPriority.Low, "Low", [EvidenceReference.CreateDetached(Guid.NewGuid(), "Condition", "1")], t3);
        var medAlert = Alert.Create(_patientId, new RuleReference("R3", 1, "Med dup"), AlertPriority.Medium, "Med", [EvidenceReference.CreateDetached(Guid.NewGuid(), "MedicationStatement", "1")], t2);
        var highOld = Alert.Create(_patientId, new RuleReference("R1", 1, "Alergia"), AlertPriority.High, "High Old", [EvidenceReference.CreateDetached(Guid.NewGuid(), "AllergyIntolerance", "1")], t1);
        var highNew = Alert.Create(_patientId, new RuleReference("R4", 1, "Critico"), AlertPriority.High, "High New", [EvidenceReference.CreateDetached(Guid.NewGuid(), "Observation", "1")], t2);

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo
            .Setup(r => r.GetByPatientIdAsync(_patientId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([lowAlert, highOld, medAlert, highNew]);

        var consentClient = CreateGrantedConsentClient();

        var handler = new GetPatientAlertsQueryHandler(
            alertRepo.Object,
            consentClient.Object,
            NullLogger<GetPatientAlertsQueryHandler>.Instance);

        var result = await handler.HandleAsync(new GetPatientAlertsQuery(_patientId, _actorId, "PROFESSIONAL", null, null, "corr-1"));

        Assert.Null(result.Message);
        Assert.Equal(4, result.Items.Count);
        Assert.Equal(highNew.AlertId, result.Items[0].AlertId);
        Assert.Equal(highOld.AlertId, result.Items[1].AlertId);
        Assert.Equal(medAlert.AlertId, result.Items[2].AlertId);
        Assert.Equal(lowAlert.AlertId, result.Items[3].AlertId);

        consentClient.Verify(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), "corr-1", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Should_ReturnDisclaimerMessageWithoutClaimingAbsenceOfRisk_When_NoAlertsExist()
    {
        var alertRepo = new Mock<IAlertRepository>();
        alertRepo
            .Setup(r => r.GetByPatientIdAsync(_patientId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var consentClient = CreateGrantedConsentClient();

        var handler = new GetPatientAlertsQueryHandler(
            alertRepo.Object,
            consentClient.Object,
            NullLogger<GetPatientAlertsQueryHandler>.Instance);

        var result = await handler.HandleAsync(new GetPatientAlertsQuery(_patientId, _actorId, "PROFESSIONAL", null, null, "corr-2"));

        Assert.Empty(result.Items);
        Assert.Equal(GetPatientAlertsQueryHandler.NoAlertsMessage, result.Message);
        consentClient.Verify(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), "corr-2", It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Should_ThrowForbidden_When_NoConsentGranted()
    {
        var alertRepo = new Mock<IAlertRepository>();
        var consentClient = new Mock<IConsentServiceClient>();
        consentClient
            .Setup(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, It.IsAny<ClinicalCategory>(), "corr-3", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(false, null, null, null, [], "NO_CONSENT"));

        var handler = new GetPatientAlertsQueryHandler(
            alertRepo.Object,
            consentClient.Object,
            NullLogger<GetPatientAlertsQueryHandler>.Instance);

        await Assert.ThrowsAsync<ForbiddenException>(() =>
            handler.HandleAsync(new GetPatientAlertsQuery(_patientId, _actorId, "PROFESSIONAL", null, null, "corr-3")));

        alertRepo.Verify(r => r.GetByPatientIdAsync(It.IsAny<Guid>(), It.IsAny<AlertPriority?>(), It.IsAny<AlertStatus?>(), It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Should_RejectQuery_When_AuditRecordingFails()
    {
        var alertRepo = new Mock<IAlertRepository>();
        alertRepo
            .Setup(r => r.GetByPatientIdAsync(_patientId, null, null, It.IsAny<CancellationToken>()))
            .ReturnsAsync([]);

        var consentClient = CreateGrantedConsentClient();
        consentClient
            .Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ThrowsAsync(new ServiceUnavailableException("Audit unavailable"));

        var handler = new GetPatientAlertsQueryHandler(
            alertRepo.Object,
            consentClient.Object,
            NullLogger<GetPatientAlertsQueryHandler>.Instance);

        await Assert.ThrowsAsync<ServiceUnavailableException>(() =>
            handler.HandleAsync(new GetPatientAlertsQuery(_patientId, _actorId, "PROFESSIONAL", null, null, "corr-4")));
    }

    private Mock<IConsentServiceClient> CreateGrantedConsentClient()
    {
        var consentId = Guid.NewGuid();
        var mock = new Mock<IConsentServiceClient>();
        mock.Setup(c => c.CheckAuthorizationAsync(_actorId, "PROFESSIONAL", _patientId, It.IsAny<ClinicalCategory>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(
                true,
                "CONSENT",
                consentId,
                null,
                [ClinicalCategory.Allergies, ClinicalCategory.Conditions, ClinicalCategory.Medications, ClinicalCategory.Observations],
                null));
        mock.Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());
        return mock;
    }
}
