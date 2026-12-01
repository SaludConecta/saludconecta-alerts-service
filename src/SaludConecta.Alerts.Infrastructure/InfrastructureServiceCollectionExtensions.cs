using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Configuration;
using Microsoft.Extensions.DependencyInjection;
using SaludConecta.Alerts.Application.Abstractions;
using SaludConecta.Alerts.Application.Commands;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Application.Queries;
using SaludConecta.Alerts.Domain.Repositories;
using SaludConecta.Alerts.Domain.Rules;
using SaludConecta.Alerts.Infrastructure.Configuration;
using SaludConecta.Alerts.Infrastructure.HttpClients;
using SaludConecta.Alerts.Infrastructure.Messaging;
using SaludConecta.Alerts.Infrastructure.Persistence;
using SaludConecta.Alerts.Infrastructure.Persistence.Repositories;

namespace SaludConecta.Alerts.Infrastructure;

public static class InfrastructureServiceCollectionExtensions
{
    public static IServiceCollection AddAlertsInfrastructure(
        this IServiceCollection services,
        IConfiguration configuration)
    {
        services.Configure<RabbitMqOptions>(configuration.GetSection(RabbitMqOptions.SectionName));
        services.Configure<ServicesOptions>(configuration.GetSection(ServicesOptions.SectionName));
        services.Configure<ServiceClientOptions>(configuration.GetSection(ServiceClientOptions.SectionName));
        services.Configure<AuthOptions>(configuration.GetSection(AuthOptions.SectionName));

        services.AddDbContext<AlertsDbContext>((serviceProvider, options) =>
        {
            var resolvedConfig = serviceProvider.GetRequiredService<IConfiguration>();
            var connectionString = resolvedConfig.GetConnectionString("Default")
                ?? "Host=localhost;Database=alerts_db;Username=alerts_user;Password=alerts_local";
            options.UseNpgsql(connectionString);
        });

        services.AddScoped<IAlertRepository, AlertRepository>();
        services.AddScoped<IRuleDefinitionRepository, RuleDefinitionRepository>();
        services.AddScoped<IOutboxWriter, OutboxWriter>();
        services.AddScoped<IInboxStore, InboxStore>();
        services.AddScoped<IUnitOfWork, EfUnitOfWork>();

        // Inconsistency rules (R1-R4)
        services.AddSingleton<IInconsistencyRule, AllergyActiveMedicationRule>();
        services.AddSingleton<IInconsistencyRule, DuplicateActiveConditionRule>();
        services.AddSingleton<IInconsistencyRule, DuplicateActiveMedicationRule>();
        services.AddSingleton<IInconsistencyRule, CriticalObservationResultRule>();

        // Application command & query handlers
        services.AddScoped<ICommandHandler<EvaluatePatientAlertsCommand, EvaluatePatientAlertsResult>, EvaluatePatientAlertsCommandHandler>();
        services.AddScoped<ICommandHandler<ReviewAlertCommand, SaludConecta.Alerts.Domain.Entities.AlertReview>, ReviewAlertCommandHandler>();
        services.AddScoped<IQueryHandler<GetPatientAlertsQuery, GetPatientAlertsResult>, GetPatientAlertsQueryHandler>();
        services.AddScoped<IQueryHandler<GetAlertDetailQuery, SaludConecta.Alerts.Domain.Entities.Alert>, GetAlertDetailQueryHandler>();
        services.AddScoped<IQueryHandler<GetAlertEvidenceQuery, IReadOnlyList<ClinicalEvidenceItemDto>>, GetAlertEvidenceQueryHandler>();
        services.AddScoped<IQueryHandler<GetAlertReviewsQuery, IReadOnlyList<SaludConecta.Alerts.Domain.Entities.AlertReview>>, GetAlertReviewsQueryHandler>();

        // HTTP Clients
        services.AddHttpClient<IServiceTokenProvider, ServiceTokenProvider>((serviceProvider, client) =>
        {
            var servicesOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServicesOptions>>().Value;
            client.BaseAddress = new Uri(servicesOptions.Iam);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        services.AddHttpClient<IIamServiceClient, IamServiceHttpClient>((serviceProvider, client) =>
        {
            var servicesOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServicesOptions>>().Value;
            client.BaseAddress = new Uri(servicesOptions.Iam);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        services.AddHttpClient<IIntegrationServiceClient, IntegrationServiceHttpClient>((serviceProvider, client) =>
        {
            var servicesOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServicesOptions>>().Value;
            client.BaseAddress = new Uri(servicesOptions.Integration);
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        services.AddHttpClient<IConsentServiceClient, ConsentServiceHttpClient>((serviceProvider, client) =>
        {
            var servicesOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServicesOptions>>().Value;
            client.BaseAddress = new Uri(servicesOptions.Consent);
            client.Timeout = TimeSpan.FromSeconds(10);
        });

        services.AddHttpClient<IConsultationServiceClient, ConsultationServiceHttpClient>((serviceProvider, client) =>
        {
            var servicesOptions = serviceProvider.GetRequiredService<Microsoft.Extensions.Options.IOptions<ServicesOptions>>().Value;
            client.BaseAddress = new Uri(servicesOptions.Consultation);
            client.Timeout = TimeSpan.FromSeconds(15);
        });

        // RabbitMQ background services
        services.AddHostedService<OutboxPublisherBackgroundService>();
        services.AddHostedService<ClinicalSummaryUpdatedConsumer>();

        return services;
    }
}
