using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Entities;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.ValueObjects;
using SaludConecta.Alerts.Infrastructure.Persistence;
using SaludConecta.Alerts.IntegrationTests.Fixtures;
using SaludConecta.Alerts.Interfaces.Auth;
using SaludConecta.Alerts.Interfaces.Resources;
using Testcontainers.PostgreSql;
using Xunit;

namespace SaludConecta.Alerts.IntegrationTests.Endpoints;

public sealed class AlertDetailEvidenceEndpointIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("alerts_us022_test")
        .WithUsername("alerts_user")
        .WithPassword("alerts_local")
        .Build();

    private readonly TestJwksSigningKeyProvider _jwtProvider = new();

    public Task InitializeAsync() => _postgres.StartAsync();

    public async Task DisposeAsync()
    {
        _jwtProvider.Dispose();
        await _postgres.DisposeAsync();
    }

    [Fact]
    public async Task Should_ReturnAlertDetailAndEvidenceWithAccessAudit_When_ProfessionalRequestsR1Alert()
    {
        var patientId = Guid.NewGuid();
        var professionalId = Guid.NewGuid();
        var allergyId = Guid.NewGuid();
        var medId = Guid.NewGuid();

        var consentMock = new Mock<IConsentServiceClient>();
        consentMock
            .Setup(c => c.CheckAuthorizationAsync(professionalId, "PROFESSIONAL", patientId, It.IsAny<ClinicalCategory>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(true, "CONSENT", Guid.NewGuid(), null, [ClinicalCategory.Allergies, ClinicalCategory.Medications], null));
        consentMock
            .Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var consultationMock = new Mock<IConsultationServiceClient>();
        consultationMock
            .Setup(c => c.GetClinicalEvidenceAsync(patientId, It.IsAny<IReadOnlyCollection<Guid>>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new ClinicalEvidenceItemDto(allergyId, "AllergyIntolerance", "Penicilina", "HIGH", DateTimeOffset.UtcNow.AddDays(-5), new ProvenanceDto("fuente-a", "est-1", "C.S. Santa Rosa", DateTimeOffset.UtcNow.AddDays(-5), "Dr. Luis", "VALIDATED")),
                new ClinicalEvidenceItemDto(medId, "MedicationStatement", "Amoxicilina 500mg", "ACTIVE", DateTimeOffset.UtcNow.AddDays(-1), new ProvenanceDto("fuente-b", "est-2", "Hospital Regional", DateTimeOffset.UtcNow.AddDays(-1), "Dra. Ana", "VALIDATED"))
            ]);

        await using var factory = new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Default"] = _postgres.GetConnectionString(),
                        ["RabbitMq:Enabled"] = "false"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IJwksSigningKeyProvider>();
                    services.AddSingleton<IJwksSigningKeyProvider>(_jwtProvider);
                    services.RemoveAll<IConsentServiceClient>();
                    services.AddSingleton(consentMock.Object);
                    services.RemoveAll<IConsultationServiceClient>();
                    services.AddSingleton(consultationMock.Object);
                });
            });

        Guid alertId;
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            var alert = Alert.Create(
                patientId,
                new RuleReference("R1", 1, "Alergia a medicamento activo"),
                AlertPriority.High,
                "Posible alergia a medicamento activo",
                [
                    EvidenceReference.CreateDetached(allergyId, "AllergyIntolerance", "1"),
                    EvidenceReference.CreateDetached(medId, "MedicationStatement", "1")
                ]);
            alertId = alert.AlertId;
            db.Alerts.Add(alert);
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _jwtProvider.CreateToken(professionalId, "PROFESSIONAL", Guid.NewGuid()));

        // GET /api/v1/alerts/{alertId}
        var detailResp = await client.GetAsync($"/api/v1/alerts/{alertId:D}");
        Assert.Equal(HttpStatusCode.OK, detailResp.StatusCode);
        var detail = await detailResp.Content.ReadFromJsonAsync<AlertResource>();
        Assert.NotNull(detail);
        Assert.Equal(alertId, detail.AlertId);
        Assert.Equal("R1", detail.Rule.RuleId);

        // GET /api/v1/alerts/{alertId}/evidence
        var evidenceResp = await client.GetAsync($"/api/v1/alerts/{alertId:D}/evidence");
        Assert.Equal(HttpStatusCode.OK, evidenceResp.StatusCode);
        var evidence = await evidenceResp.Content.ReadFromJsonAsync<List<AlertEvidenceItemResource>>();
        Assert.NotNull(evidence);
        Assert.Equal(2, evidence.Count);
        Assert.Contains(evidence, e => e.ResourceType == "AllergyIntolerance" && e.Display == "Penicilina" && e.Provenance.SourceId == "fuente-a");
        Assert.Contains(evidence, e => e.ResourceType == "MedicationStatement" && e.Display == "Amoxicilina 500mg" && e.Provenance.SourceId == "fuente-b");

        // Verify access was audited for both detail and evidence
        consentMock.Verify(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), It.IsAny<string>(), It.IsAny<CancellationToken>()), Times.Exactly(2));

        // Non-existent alert -> 404
        var notFoundResp = await client.GetAsync($"/api/v1/alerts/{Guid.NewGuid():D}/evidence");
        Assert.Equal(HttpStatusCode.NotFound, notFoundResp.StatusCode);
    }
}
