using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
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

public sealed class AlertReviewsEndpointIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("alerts_us023_test")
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
    public async Task Should_RecordReviewUpdateAlertStatusEnqueueOutboxAndRejectEmptyObservation_When_ProfessionalReviewsAlert()
    {
        var patientId = Guid.NewGuid();
        var professionalId = Guid.NewGuid();
        var allergyId = Guid.NewGuid();

        var consentMock = new Mock<IConsentServiceClient>();
        consentMock
            .Setup(c => c.CheckAuthorizationAsync(professionalId, "PROFESSIONAL", patientId, It.IsAny<ClinicalCategory>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(true, "CONSENT", Guid.NewGuid(), null, [ClinicalCategory.Allergies], null));
        consentMock
            .Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        var iamMock = new Mock<IIamServiceClient>();
        iamMock
            .Setup(i => i.GetUserFullNameAsync(professionalId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync("Dr. Luis Mendoza");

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
                    services.RemoveAll<IIamServiceClient>();
                    services.AddSingleton(iamMock.Object);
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
                [EvidenceReference.CreateDetached(allergyId, "AllergyIntolerance", "1")]);
            alertId = alert.AlertId;
            db.Alerts.Add(alert);
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _jwtProvider.CreateToken(professionalId, "PROFESSIONAL", Guid.NewGuid()));

        // 1. US023 E02: Review without observation -> 400 ProblemDetails
        var invalidResp = await client.PostAsJsonAsync(
            $"/api/v1/alerts/{alertId:D}/reviews",
            new { decision = "DISMISSED", observation = "" });
        Assert.Equal(HttpStatusCode.BadRequest, invalidResp.StatusCode);
        var problemBody = await invalidResp.Content.ReadAsStringAsync();
        Assert.Contains("obligatoria", problemBody, StringComparison.OrdinalIgnoreCase);

        // 2. US023 E01 / TS013: Valid review -> 201 Created
        var createResp = await client.PostAsJsonAsync(
            $"/api/v1/alerts/{alertId:D}/reviews",
            new { decision = "DISMISSED", observation = "Se verificó historia clínica; no corresponde reacción activa." });
        Assert.Equal(HttpStatusCode.Created, createResp.StatusCode);

        var createdReview = await createResp.Content.ReadFromJsonAsync<AlertReviewResource>();
        Assert.NotNull(createdReview);
        Assert.Equal("DISMISSED", createdReview.Decision);
        Assert.Equal("Dr. Luis Mendoza", createdReview.Reviewer.FullName);
        Assert.Equal(professionalId, createdReview.Reviewer.Id);

        // 3. GET /api/v1/alerts/{alertId}/reviews -> 200 with review history
        var historyResp = await client.GetAsync($"/api/v1/alerts/{alertId:D}/reviews");
        Assert.Equal(HttpStatusCode.OK, historyResp.StatusCode);
        var history = await historyResp.Content.ReadFromJsonAsync<List<AlertReviewResource>>();
        Assert.NotNull(history);
        var savedReview = Assert.Single(history);
        Assert.Equal(createdReview.ReviewId, savedReview.ReviewId);

        // 4. Verify DB state: alert is REVIEWED, evidence is intact (TS013), AlertReviewedEvent is in outbox
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            var dbAlert = await db.Alerts
                .Include(a => a.EvidenceReferences)
                .FirstAsync(a => a.AlertId == alertId);

            Assert.Equal(AlertStatus.Reviewed, dbAlert.Status);
            Assert.Single(dbAlert.EvidenceReferences);
            Assert.Equal(allergyId, dbAlert.EvidenceReferences.First().ResourceId);

            var outboxEvent = await db.OutboxMessages.FirstOrDefaultAsync(m => m.EventType == "AlertReviewedEvent");
            Assert.NotNull(outboxEvent);
            Assert.Equal("alert-reviewed", outboxEvent.RoutingKey);
            Assert.DoesNotContain("historia clínica", outboxEvent.Payload);
        }
    }
}
