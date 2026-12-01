using System.Text;
using System.Text.Json;
using Microsoft.AspNetCore.Hosting;
using Microsoft.AspNetCore.Mvc.Testing;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using Microsoft.Extensions.DependencyInjection.Extensions;
using Moq;
using RabbitMQ.Client;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Rules;
using SaludConecta.Alerts.Infrastructure.Persistence;
using Testcontainers.PostgreSql;
using Testcontainers.RabbitMq;
using Xunit;

namespace SaludConecta.Alerts.IntegrationTests.Messaging;

public sealed class RulesEngineIntegrationTests : IAsyncLifetime
{
    private readonly PostgreSqlContainer _postgres = new PostgreSqlBuilder()
        .WithImage("postgres:16-alpine")
        .WithDatabase("alerts_test")
        .WithUsername("alerts_user")
        .WithPassword("alerts_local")
        .Build();

    private readonly RabbitMqContainer _rabbitMq = new RabbitMqBuilder()
        .WithImage("rabbitmq:3.13-management-alpine")
        .WithUsername("saludconecta")
        .WithPassword("saludconecta_local")
        .Build();

    public async Task InitializeAsync()
    {
        await Task.WhenAll(_postgres.StartAsync(), _rabbitMq.StartAsync());
    }

    public async Task DisposeAsync()
    {
        await Task.WhenAll(_postgres.DisposeAsync().AsTask(), _rabbitMq.DisposeAsync().AsTask());
    }

    [Fact]
    public async Task Should_EvaluateRulesPublishAlertGeneratedAndAvoidDuplicates_When_ClinicalSummaryUpdatedArrives()
    {
        var patientId = Guid.NewGuid();
        var allergyId = Guid.NewGuid();
        var medId = Guid.NewGuid();
        var glucoseId = Guid.NewGuid();

        var integrationMock = new Mock<IIntegrationServiceClient>();
        integrationMock
            .Setup(c => c.GetIntegratedResourcesAsync(patientId, It.IsAny<string>(), It.IsAny<CancellationToken>()))
            .ReturnsAsync([
                new NormalizedClinicalResource(allergyId, "AllergyIntolerance", "fuente-a", "alg-1", "1", "penicillin", "urn:saludconecta:substance", "Penicilina", "active", null, [], null, null, null, null, null, DateTimeOffset.UtcNow, null),
                new NormalizedClinicalResource(medId, "MedicationStatement", "fuente-b", "med-1", "1", "amoxicillin", null, "Amoxicilina", null, "active", ["penicillin"], null, null, null, null, null, DateTimeOffset.UtcNow, null),
                new NormalizedClinicalResource(glucoseId, "Observation", "fuente-a", "obs-1", "1", "2345-7", "http://loinc.org", "Glucosa", null, null, [], 420m, 70m, 110m, "CRITICAL", DateTimeOffset.UtcNow, null, null)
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
                        ["RabbitMq:Host"] = _rabbitMq.Hostname,
                        ["RabbitMq:Port"] = _rabbitMq.GetMappedPublicPort(5672).ToString(),
                        ["RabbitMq:Username"] = "saludconecta",
                        ["RabbitMq:Password"] = "saludconecta_local",
                        ["RabbitMq:ExchangeName"] = "saludconecta.events",
                        ["RabbitMq:Enabled"] = "true"
                    });
                });
                builder.ConfigureServices(services =>
                {
                    services.RemoveAll<IIntegrationServiceClient>();
                    services.AddSingleton(integrationMock.Object);
                });
            });

        // Start host
        using var client = factory.CreateClient();
        var healthResponse = await client.GetAsync("/health");
        healthResponse.EnsureSuccessStatusCode();

        // Bind a test queue to receive AlertGeneratedEvent
        var rabbitFactory = new ConnectionFactory
        {
            HostName = _rabbitMq.Hostname,
            Port = _rabbitMq.GetMappedPublicPort(5672),
            UserName = "saludconecta",
            Password = "saludconecta_local"
        };

        await using var connection = await rabbitFactory.CreateConnectionAsync();
        await using var channel = await connection.CreateChannelAsync();
        await channel.ExchangeDeclareAsync("saludconecta.events", ExchangeType.Topic, durable: true, autoDelete: false);
        var testQueue = (await channel.QueueDeclareAsync()).QueueName;
        await channel.QueueBindAsync(testQueue, "saludconecta.events", "alert-generated");

        // Wait briefly for consumer to bind
        await Task.Delay(1500);

        // Publish first ClinicalSummaryUpdatedEvent
        var event1 = JsonSerializer.Serialize(new
        {
            eventId = Guid.NewGuid(),
            eventType = "ClinicalSummaryUpdatedEvent",
            version = 1,
            occurredAt = DateTimeOffset.UtcNow,
            correlationId = "corr-ts011",
            producer = "consultation-service",
            payload = new { patientId, resourceIds = new[] { allergyId, medId, glucoseId }, resourceTypes = new[] { "AllergyIntolerance", "MedicationStatement", "Observation" } }
        });

        await channel.BasicPublishAsync(
            exchange: "saludconecta.events",
            routingKey: "clinical-summary-updated",
            body: Encoding.UTF8.GetBytes(event1));

        // Poll DB for the 2 HIGH alerts (R1 and R4)
        var deadline = DateTimeOffset.UtcNow.AddSeconds(15);
        int alertCount = 0;
        while (DateTimeOffset.UtcNow < deadline)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            alertCount = await db.Alerts.CountAsync(a => a.PatientId == patientId);
            if (alertCount == 2)
                break;
            await Task.Delay(300);
        }

        Assert.Equal(2, alertCount);

        // Verify AlertGeneratedEvent messages published via Outbox
        var receivedEvents = new List<string>();
        var pubDeadline = DateTimeOffset.UtcNow.AddSeconds(15);
        while (DateTimeOffset.UtcNow < pubDeadline && receivedEvents.Count < 2)
        {
            var delivery = await channel.BasicGetAsync(testQueue, autoAck: true);
            if (delivery is not null)
            {
                receivedEvents.Add(Encoding.UTF8.GetString(delivery.Body.ToArray()));
            }
            else
            {
                await Task.Delay(300);
            }
        }

        Assert.Equal(2, receivedEvents.Count);
        Assert.All(receivedEvents, body => Assert.Contains("\"AlertGeneratedEvent\"", body));

        // TS012: Publish a second ClinicalSummaryUpdatedEvent with new eventId and same resource versions
        var event2Id = Guid.NewGuid();
        var event2 = JsonSerializer.Serialize(new
        {
            eventId = event2Id,
            eventType = "ClinicalSummaryUpdatedEvent",
            version = 1,
            occurredAt = DateTimeOffset.UtcNow,
            correlationId = "corr-ts012",
            producer = "consultation-service",
            payload = new { patientId, resourceIds = new[] { allergyId, medId, glucoseId }, resourceTypes = new[] { "AllergyIntolerance", "MedicationStatement", "Observation" } }
        });

        await channel.BasicPublishAsync(
            exchange: "saludconecta.events",
            routingKey: "clinical-summary-updated",
            body: Encoding.UTF8.GetBytes(event2));

        // Wait for event2 to be recorded in inbox_messages
        var inboxDeadline = DateTimeOffset.UtcNow.AddSeconds(10);
        bool event2Processed = false;
        while (DateTimeOffset.UtcNow < inboxDeadline)
        {
            using var scope = factory.Services.CreateScope();
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            event2Processed = await db.InboxMessages.AnyAsync(i => i.EventId == event2Id);
            if (event2Processed)
                break;
            await Task.Delay(300);
        }

        Assert.True(event2Processed);

        using (var scope = factory.Services.CreateScope())
        {
            var db = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
            var alerts = await db.Alerts.Where(a => a.PatientId == patientId).ToListAsync();
            Assert.Equal(2, alerts.Count);
            Assert.Contains(alerts, a => a.Rule.RuleId == "R1" && a.Priority == AlertPriority.High);
            Assert.Contains(alerts, a => a.Rule.RuleId == "R4" && a.Priority == AlertPriority.High);
        }
    }
}
