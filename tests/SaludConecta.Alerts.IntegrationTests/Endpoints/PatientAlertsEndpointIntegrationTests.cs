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

public sealed class PatientAlertsEndpointIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("alerts_us021_test")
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
    public async Task Should_ReturnOrderedAlertsAndEmptyDisclaimer_When_ProfessionalIsAuthorized()
    {
        var patientWithAlerts = Guid.NewGuid();
        var patientWithoutAlerts = Guid.NewGuid();
        var professionalId = Guid.NewGuid();

        var consentMock = new Mock<IConsentServiceClient>();
        consentMock
            .Setup(c => c.CheckAuthorizationAsync(professionalId, "PROFESSIONAL", It.IsAny<Guid>(), It.IsAny<ClinicalCategory>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(new AuthorizationCheckResult(
                true,
                "CONSENT",
                Guid.NewGuid(),
                null,
                [ClinicalCategory.Allergies, ClinicalCategory.Conditions, ClinicalCategory.Medications, ClinicalCategory.Observations],
                null));
        consentMock
            .Setup(c => c.RecordAccessAsync(It.IsAny<RecordAccessInput>(), It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync(Guid.NewGuid());

        await using var factory = CreateFactory(consentMock.Object);

        // Seed HIGH, MEDIUM, LOW alerts for patientWithAlerts
        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            var t1 = DateTimeOffset.UtcNow.AddHours(-2);
            var t2 = DateTimeOffset.UtcNow.AddHours(-1);

            db.Alerts.AddRange(
                Alert.Create(patientWithAlerts, new RuleReference("R2", 1, "Diag dup"), AlertPriority.Low, "Diagnostico duplicado", [EvidenceReference.CreateDetached(Guid.NewGuid(), "Condition", "1")], t2),
                Alert.Create(patientWithAlerts, new RuleReference("R3", 1, "Med dup"), AlertPriority.Medium, "Medicamento duplicado", [EvidenceReference.CreateDetached(Guid.NewGuid(), "MedicationStatement", "1")], t2),
                Alert.Create(patientWithAlerts, new RuleReference("R1", 1, "Alergia"), AlertPriority.High, "Posible alergia a medicamento activo", [EvidenceReference.CreateDetached(Guid.NewGuid(), "AllergyIntolerance", "1")], t1),
                Alert.Create(patientWithAlerts, new RuleReference("R4", 1, "Critico"), AlertPriority.High, "Resultado critico", [EvidenceReference.CreateDetached(Guid.NewGuid(), "Observation", "1")], t2));
            await db.SaveChangesAsync();
        }

        using var client = factory.CreateClient();

        // 1. Unauthenticated -> 401
        var unauthResponse = await client.GetAsync($"/api/v1/patients/{patientWithAlerts:D}/alerts");
        Assert.Equal(HttpStatusCode.Unauthorized, unauthResponse.StatusCode);

        // 2. Patient role -> 403
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _jwtProvider.CreateToken(Guid.NewGuid(), "PATIENT", patientId: patientWithAlerts));
        var forbiddenRoleResponse = await client.GetAsync($"/api/v1/patients/{patientWithAlerts:D}/alerts");
        Assert.Equal(HttpStatusCode.Forbidden, forbiddenRoleResponse.StatusCode);

        // 3. Professional with consent -> 200 ordered HIGH (newest first), MEDIUM, LOW
        client.DefaultRequestHeaders.Authorization = new AuthenticationHeaderValue("Bearer", _jwtProvider.CreateToken(professionalId, "PROFESSIONAL", Guid.NewGuid()));
        var okResponse = await client.GetAsync($"/api/v1/patients/{patientWithAlerts:D}/alerts");
        Assert.Equal(HttpStatusCode.OK, okResponse.StatusCode);

        var body = await okResponse.Content.ReadFromJsonAsync<AlertListResource>();
        Assert.NotNull(body);
        Assert.Null(body.Message);
        Assert.Equal(4, body.Items.Count);
        Assert.Equal(["HIGH", "HIGH", "MEDIUM", "LOW"], body.Items.Select(i => i.Priority).ToArray());
        Assert.Equal("R4", body.Items[0].Rule.RuleId);
        Assert.Equal("R1", body.Items[1].Rule.RuleId);

        // 4. Filter by priority=HIGH
        var filteredResponse = await client.GetAsync($"/api/v1/patients/{patientWithAlerts:D}/alerts?priority=HIGH");
        Assert.Equal(HttpStatusCode.OK, filteredResponse.StatusCode);
        var filteredBody = await filteredResponse.Content.ReadFromJsonAsync<AlertListResource>();
        Assert.NotNull(filteredBody);
        Assert.Equal(2, filteredBody.Items.Count);
        Assert.All(filteredBody.Items, a => Assert.Equal("HIGH", a.Priority));

        // 5. Patient with no alerts -> 200 with disclaimer message (US021 E02)
        var emptyResponse = await client.GetAsync($"/api/v1/patients/{patientWithoutAlerts:D}/alerts");
        Assert.Equal(HttpStatusCode.OK, emptyResponse.StatusCode);
        var emptyBody = await emptyResponse.Content.ReadFromJsonAsync<AlertListResource>();
        Assert.NotNull(emptyBody);
        Assert.Empty(emptyBody.Items);
        Assert.NotNull(emptyBody.Message);
        Assert.Contains("no descarta riesgos", emptyBody.Message, StringComparison.OrdinalIgnoreCase);
    }

    private WebApplicationFactory<Program> CreateFactory(IConsentServiceClient consentClient)
    {
        return new WebApplicationFactory<Program>()
            .WithWebHostBuilder(builder =>
            {
                builder.UseEnvironment("Testing");
                builder.ConfigureAppConfiguration((_, config) =>
                {
                    config.AddInMemoryCollection(new Dictionary<string, string?>
                    {
                        ["ConnectionStrings:Default"] = _postgres.GetConnectionString(),
                        ["RabbitMq:Enabled"] = "false",
                        ["Auth:Issuer"] = "saludconecta-iam",
                        ["Auth:Audience"] = "saludconecta-api"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IJwksSigningKeyProvider>();
                    services.AddSingleton<IJwksSigningKeyProvider>(_jwtProvider);

                    services.RemoveAll<IConsentServiceClient>();
                    services.AddSingleton(consentClient);
                });
            });
    }
}
