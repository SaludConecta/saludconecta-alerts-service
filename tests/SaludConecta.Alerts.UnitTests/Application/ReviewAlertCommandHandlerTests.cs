using Microsoft.Extensions.Logging.Abstractions;
using Moq;
using SaludConecta.Alerts.Application.Commands;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.ValueObjects;
using Xunit;

namespace SaludConecta.Alerts.UnitTests.Application;

public sealed class ReviewAlertCommandHandlerTests
{
    private readonly Guid _patientId = Guid.NewGuid();
    private readonly Guid _reviewerId = Guid.NewGuid();

    [Fact]
    public async Task Should_MarkAlertReviewedEnqueueOutboxAndPreserveEvidence_When_ReviewIsValid()
    {
        var evidenceId = Guid.NewGuid();
        var alert = Alert.Create(
            _patientId,
            new RuleReference("R1", 1, "Alergia a medicamento activo"),
            AlertPriority.High,
            "Posible alergia a medicamento activo",
            [EvidenceReference.CreateDetached(evidenceId, "AllergyIntolerance", "1")]);
        alert.ClearDomainEvents();

        var alertRepo = new Mock<IAlertRepository>();
        alertRepo.Setup(r => r.GetByIdAsync(alert.AlertId, It.IsAny<CancellationToken>())).ReturnsAsync(alert);

        var consentClient = new Mock<IConsentServiceClient>();
        consentClient
            .Setup(c => c.CheckAuthorizationAsync(_reviewerId, "PROFESSIONAL", _patientId, It.IsAny<ClinicalCategory>(), "corr-rev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(true, "CONSENT", Guid.NewGuid(), null, [ClinicalCategory.Allergies], null));
        consentClient
            .Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), "corr-rev", It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var iamClient = new Mock<IIamServiceClient>();
        iamClient
            .Setup(i => i.GetUserFullNameAsync(_reviewerId, "corr-rev", It.IsAny<CancellationToken>()))
            .ReturnsAsync("Dr. Luis Mendoza");

        var outboxWriter = new Mock<IOutboxWriter>();
        var unitOfWork = new Mock<IUnitOfWork>();

        var handler = new ReviewAlertCommandHandler(
            alertRepo.Object,
            consentClient.Object,
            iamClient.Object,
            outboxWriter.Object,
            unitOfWork.Object,
            NullLogger<ReviewAlertCommandHandler>.Instance);

        var review = await handler.HandleAsync(new ReviewAlertCommand(
            alert.AlertId,
            _reviewerId,
            "PROFESSIONAL",
            ReviewDecision.Dismissed,
            "El paciente toleró el esquema previo sin reacción adversa.",
            "corr-rev"));

        Assert.Equal(AlertStatus.Reviewed, alert.Status);
        Assert.Single(alert.Reviews);
        Assert.Equal("Dr. Luis Mendoza", review.ReviewerFullName);
        Assert.Equal(ReviewDecision.Dismissed, review.Decision);
        // TS013: Evidence references are untouched
        Assert.Single(alert.EvidenceReferences);
        Assert.Equal(evidenceId, alert.EvidenceReferences.First().ResourceId);

        outboxWriter.Verify(o => o.EnqueueAsync("AlertReviewedEvent", "alert-reviewed", 1, "corr-rev", It.IsAny<object>(), It.IsAny<CancellationToken>()), Times.Once);
        unitOfWork.Verify(u => u.SaveChangesAsync(It.IsAny<CancellationToken>()), Times.Once);
    }

    [Theory]
    [InlineData(null)]
    [InlineData("")]
    [InlineData("   ")]
    [InlineData("abc")]
    public async Task Should_ThrowValidationException_When_ObservationIsMissingOrTooShort(string? observation)
    {
        var handler = new ReviewAlertCommandHandler(
            new Mock<IAlertRepository>().Object,
            new Mock<IConsentServiceClient>().Object,
            new Mock<IIamServiceClient>().Object,
            new Mock<IOutboxWriter>().Object,
            new Mock<IUnitOfWork>().Object,
            NullLogger<ReviewAlertCommandHandler>.Instance);

        var ex = await Assert.ThrowsAsync<DomainValidationException>(() =>
            handler.HandleAsync(new ReviewAlertCommand(
                Guid.NewGuid(),
                _reviewerId,
                "PROFESSIONAL",
                ReviewDecision.Dismissed,
                observation,
                "corr-invalid")));

        Assert.True(ex.Errors.ContainsKey("observation"));
    }
}
