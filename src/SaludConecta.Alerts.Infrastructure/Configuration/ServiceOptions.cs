namespace SaludConecta.Alerts.Infrastructure.Configuration;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string Username { get; set; } = "saludconecta";
    public string Password { get; set; } = "saludconecta_local";
    public string ExchangeName { get; set; } = "saludconecta.events";
    public bool Enabled { get; set; } = true;
}

public sealed class ServicesOptions
{
    public const string SectionName = "Services";

    public string Iam { get; set; } = "http://localhost:5101";
    public string Consent { get; set; } = "http://localhost:5102";
    public string Integration { get; set; } = "http://localhost:5103";
    public string Consultation { get; set; } = "http://localhost:5104";
    public string Alerts { get; set; } = "http://localhost:5105";
}

public sealed class ServiceClientOptions
{
    public const string SectionName = "ServiceClient";

    public string ClientId { get; set; } = "alerts-service";
    public string ClientSecret { get; set; } = "local-alerts-secret";
}

public sealed class AuthOptions
{
    public const string SectionName = "Auth";

    public string Issuer { get; set; } = "saludconecta-iam";
    public string Audience { get; set; } = "saludconecta-api";
    public string JwksUrl { get; set; } = "http://localhost:5101/.well-known/jwks.json";
}
