using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Ports;

namespace SaludConecta.Alerts.Infrastructure.HttpClients;

public sealed class IamServiceHttpClient : IIamServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly IServiceTokenProvider _tokenProvider;
    private readonly ILogger<IamServiceHttpClient> _logger;

    public IamServiceHttpClient(
        HttpClient httpClient,
        IServiceTokenProvider tokenProvider,
        ILogger<IamServiceHttpClient> logger)
    {
        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _logger = logger;
    }

    public async Task<string> GetUserFullNameAsync(
        Guid userId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        try
        {
            var token = await _tokenProvider.GetAccessTokenAsync(correlationId, cancellationToken);

            using var request = new HttpRequestMessage(HttpMethod.Get, $"/internal/v1/users/{userId:D}");
            request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
            if (!string.IsNullOrWhiteSpace(correlationId))
            {
                request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);
            }

            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogWarning(
                    "IAM service returned {StatusCode} while resolving user {UserId}. Using fallback display name. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    userId,
                    correlationId);
                return "Profesional";
            }

            var dto = await response.Content.ReadFromJsonAsync<InternalUserResponseDto>(cancellationToken: cancellationToken);
            return !string.IsNullOrWhiteSpace(dto?.FullName) ? dto.FullName : "Profesional";
        }
        catch (Exception ex)
        {
            _logger.LogWarning(
                ex,
                "Failed to resolve user {UserId} fullName from IAM. Using fallback display name. CorrelationId: {CorrelationId}",
                userId,
                correlationId);
            return "Profesional";
        }
    }

    private sealed class InternalUserResponseDto
    {
        [JsonPropertyName("fullName")]
        public string? FullName { get; set; }
    }
}
