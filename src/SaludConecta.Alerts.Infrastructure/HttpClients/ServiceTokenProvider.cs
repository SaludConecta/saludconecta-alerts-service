using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using Microsoft.Extensions.Options;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Infrastructure.Configuration;

namespace SaludConecta.Alerts.Infrastructure.HttpClients;

public interface IServiceTokenProvider
{
    Task<string> GetAccessTokenAsync(string correlationId, CancellationToken cancellationToken = default);
}

public sealed class ServiceTokenProvider : IServiceTokenProvider
{
    private readonly HttpClient _httpClient;
    private readonly ServiceClientOptions _clientOptions;
    private readonly ILogger<ServiceTokenProvider> _logger;
    private readonly SemaphoreSlim _semaphore = new(1, 1);

    private string? _cachedToken;
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    public ServiceTokenProvider(
        HttpClient httpClient,
        IOptions<ServiceClientOptions> clientOptions,
        ILogger<ServiceTokenProvider> logger)
    {
        _httpClient = httpClient;
        _clientOptions = clientOptions.Value;
        _logger = logger;
    }

    public async Task<string> GetAccessTokenAsync(string correlationId, CancellationToken cancellationToken = default)
    {
        if (!string.IsNullOrWhiteSpace(_cachedToken) && DateTimeOffset.UtcNow < _expiresAt.AddSeconds(-30))
        {
            return _cachedToken;
        }

        await _semaphore.WaitAsync(cancellationToken);
        try
        {
            if (!string.IsNullOrWhiteSpace(_cachedToken) && DateTimeOffset.UtcNow < _expiresAt.AddSeconds(-30))
            {
                return _cachedToken;
            }

            using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/v1/service-tokens")
            {
                Content = JsonContent.Create(new
                {
                    clientId = _clientOptions.ClientId,
                    clientSecret = _clientOptions.ClientSecret
                })
            };

            if (!string.IsNullOrWhiteSpace(correlationId))
            {
                request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Failed to obtain service token from IAM. Status: {StatusCode}. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    correlationId);
                throw new ServiceUnavailableException("No se pudo autenticar el servicio con IAM.");
            }

            var payload = await response.Content.ReadFromJsonAsync<ServiceTokenResponseDto>(cancellationToken: cancellationToken)
                ?? throw new ServiceUnavailableException("Respuesta inválida al obtener token de servicio.");

            _cachedToken = payload.AccessToken;
            _expiresAt = DateTimeOffset.UtcNow.AddSeconds(payload.ExpiresIn > 0 ? payload.ExpiresIn : 300);

            return _cachedToken;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(ex, "IAM service unreachable while obtaining service token. CorrelationId: {CorrelationId}", correlationId);
            throw new ServiceUnavailableException("Servicio IAM no disponible.", ex);
        }
        finally
        {
            _semaphore.Release();
        }
    }

    private sealed class ServiceTokenResponseDto
    {
        [JsonPropertyName("accessToken")]
        public string AccessToken { get; set; } = string.Empty;

        [JsonPropertyName("expiresIn")]
        public int ExpiresIn { get; set; }
    }
}
