using RabbitMQ.Client;

namespace SaludConecta.Alerts.Infrastructure.Configuration;

public sealed class RabbitMqOptions
{
    public const string SectionName = "RabbitMq";

    public string Host { get; set; } = "localhost";
    public int Port { get; set; } = 5672;
    public string Username { get; set; } = "saludconecta";
    public string Password { get; set; } = "saludconecta_local";
    public string VirtualHost { get; set; } = "/";
    public string ExchangeName { get; set; } = "saludconecta.events";
    public bool Enabled { get; set; } = true;

    /// <summary>
    /// RabbitMq__UseTls: connect with AMQPS (TLS), as managed brokers such as CloudAMQP require (port 5671).
    /// The server certificate is validated against <see cref="Host"/>.
    /// </summary>
    public bool UseTls { get; set; }

    public ConnectionFactory CreateConnectionFactory(string clientProvidedName) => new()
    {
        HostName = Host,
        Port = Port,
        UserName = Username,
        Password = Password,
        VirtualHost = VirtualHost,
        ClientProvidedName = clientProvidedName,
        Ssl = new SslOption { Enabled = UseTls, ServerName = Host }
    };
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
