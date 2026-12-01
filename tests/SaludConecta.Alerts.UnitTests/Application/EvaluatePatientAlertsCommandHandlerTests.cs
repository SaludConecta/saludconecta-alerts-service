using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SaludConecta.Alerts.Application.Commands;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.Rules;
using Xunit;

namespace SaludConecta.Alerts.UnitTests.Application;

public sealed class EvaluatePatientAlertsCommandHandlerTests
{
    [Fact]
    public async Task Should_CreateHighAlertAndEnqueueOutboxEvent_When_R1Triggers()
    {
        var patientId = Guid.NewGuid();
        var allergyId = Guid.NewGuid();
        var medId = Guid.NewGuid();

        var integrationClient = new Mock<IIntegrationServiceClient>();
        integrationClient
            .Setup(c => c.GetIntegratedResourcesAsync(patientId, "corr-1", It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new NormalizedClinicalResource(allergyId, "AllergyIntolerance", "fuente-a", "a1", "1", "penicillin", "urn:saludconecta:substance", "Penicilina", "active", null, [], null, null, null, null, null, DateTimeOffset.UtcNow, null),
                new NormalizedClinicalResource(medId, "MedicationStatement", "fuente-b", "m1", "1", "amoxicillin", null, "Amoxicilina", null, "active", ["penicillin"], null, null, null, null, null, DateTimeOffset.UtcNow, null)
            ]);

        var ruleDefRepo = new Mock<IRuleDefinitionRepository>();
        ruleDefRepo
            .Setup(r => r.GetEnabledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new RuleDefinition("R1", 1, "Alergia a medicamento activo", AlertPriority.High, RuleStatus.Enabled)
            ]);

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo
            .Setup(r => r.ExistsByFingerprintAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var outboxWriter = new Mock<IOutboxWriter>();
        var unitOfWork = new Mock<IUnitOfWork>();

        var handler = new EvaluatePatientAlertsCommandHandler(
            integrationClient.Object,
            ruleDefRepo.Object,
            alertRepo.Object,
            outboxWriter.Object,
            unitOfWork.Object,
            [new AllergyActiveMedicationRule()],
            NullLogger<EvaluatePatientAlertsCommandHandler>.Instance);

        var result = await handler.HandleAsync(new EvaluatePatientAlertsCommand(patientId, "corr-1"));

        Assert.Equal(1, result.AlertsCreated);
        alertRepo.Verify(r => r.AddAsync(It.Is<Alert>(a => a.Priority == AlertPriority.High && a.Rule.RuleId == "R1"), It.IsAny<CancellationToken>()), Times.Once);
        outboxWriter.Verify(o => o.EnqueueAsync("AlertGeneratedEvent", "alert-generated", 1, "corr-1", It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Fact]
    public async Task Should_NotCreateDuplicateAlert_When_FingerprintAlreadyExists()
    {
        var patientId = Guid.NewGuid();
        var obsId = Guid.NewGuid();

        var integrationClient = new Mock<IIntegrationServiceClient>();
        integrationClient
            .Setup(c => c.GetIntegratedResourcesAsync(patientId, "corr-2", It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new NormalizedClinicalResource(obsId, "Observation", "fuente-a", "o1", "1", "2345-7", "http://loinc.org", "Glucosa", null, null, [], 420m, 70m, 110m, "CRITICAL", DateTimeOffset.UtcNow, null, null)
            ]);

        var ruleDefRepo = new Mock<IRuleDefinitionRepository>();
        ruleDefRepo
            .Setup(r => r.GetEnabledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new RuleDefinition("R4", 1, "Resultado crítico", AlertPriority.High, RuleStatus.Enabled)
            ]);

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo
            .Setup(r => r.ExistsByFingerprintAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(true);

        var outboxWriter = new Mock<IOutboxWriter>();
        var unitOfWork = new Mock<IUnitOfWork>();

        var handler = new EvaluatePatientAlertsCommandHandler(
            integrationClient.Object,
            ruleDefRepo.Object,
            alertRepo.Object,
            outboxWriter.Object,
            unitOfWork.Object,
            [new CriticalObservationResultRule()],
            NullLogger<EvaluatePatientAlertsCommandHandler>.Instance);

        var result = await handler.HandleAsync(new EvaluatePatientAlertsCommand(patientId, "corr-2"));

        Assert.Equal(0, result.AlertsCreated);
        alertRepo.Verify(r => r.AddAsync(It.IsAny<Alert>(), It.IsAny<CancellationToken>()), Times.Never);
        outboxWriter.Verify(o => o.EnqueueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Never);
    }

    [Fact]
    public async Task Should_NotEnqueueAlertGeneratedEvent_When_MediumAlertIsCreated()
    {
        var patientId = Guid.NewGuid();

        var integrationClient = new Mock<IIntegrationServiceClient>();
        integrationClient
            .Setup(c => c.GetIntegratedResourcesAsync(patientId, "corr-3", It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new NormalizedClinicalResource(Guid.NewGuid(), "MedicationStatement", "fuente-a", "m1", "1", "metformin", null, "Metformina", null, "active", [], null, null, null, null, null, DateTimeOffset.UtcNow, null),
                new NormalizedClinicalResource(Guid.NewGuid(), "MedicationStatement", "fuente-b", "m2", "1", "metformin", null, "Metformina", null, "active", [], null, null, null, null, null, DateTimeOffset.UtcNow, null)
            ]);

        var ruleDefRepo = new Mock<IRuleDefinitionRepository>();
        ruleDefRepo
            .Setup(r => r.GetEnabledAsync(It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new RuleDefinition("R3", 1, "Medicamento duplicado", AlertPriority.Medium, RuleStatus.Enabled)
            ]);

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo
            .Setup(r => r.ExistsByFingerprintAsync(It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(false);

        var outboxWriter = new Mock<IOutboxWriter>();
        var unitOfWork = new Mock<IUnitOfWork>();

        var handler = new EvaluatePatientAlertsCommandHandler(
            integrationClient.Object,
            ruleDefRepo.Object,
            alertRepo.Object,
            outboxWriter.Object,
            unitOfWork.Object,
            [new DuplicateActiveMedicationRule()],
            NullLogger<EvaluatePatientAlertsCommandHandler>.Instance);

        var result = await handler.HandleAsync(new EvaluatePatientAlertsCommand(patientId, "corr-3"));

        Assert.Equal(1, result.AlertsCreated);
        outboxWriter.Verify(o => o.EnqueueAsync(It.IsAny<string>(), It.IsAny<string>(), It.IsAny<int>(), It.IsAny<string>(), It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Never);
        unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }
}
