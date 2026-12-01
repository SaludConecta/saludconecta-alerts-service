using System.Net;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Enums;
using SaludConecta.Alerts.Domain.Exceptions;

namespace SaludConecta.Alerts.Infrastructure.HttpClients;

public sealed class ConsentServiceHttpClient : IConsentServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly IServiceTokenProvider _tokenProvider;
    private readonly ILogger<ConsentServiceHttpClient> _logger;

    public ConsentServiceHttpClient(
        HttpClient httpClient,
        IServiceTokenProvider tokenProvider,
        ILogger<ConsentServiceHttpClient> logger)
    {
        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _logger = logger;
    }

    public async Task<AuthorizationCheckResult> CheckAuthorizationAsync(
        Guid actorId,
        string role,
        Guid patientId,
        ClinicalCategory category,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var token = await _tokenProvider.GetAccessTokenAsync(correlationId, cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/v1/authorizations/check")
        {
            Content = JsonContent.Create(new
            {
                actorId,
                role,
                patientId,
                category = ToContractCategory(category)
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);
        }

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (!response.IsSuccessStatusCode)
            {
                _logger.LogError(
                    "Consent service authorization check returned {StatusCode} for actor {ActorId} and patient {PatientId}. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    actorId,
                    patientId,
                    correlationId);
                throw new ServiceUnavailableException("No se pudo verificar la autorización con el servicio de consentimientos.");
            }

            var dto = await response.Content.ReadFromJsonAsync<AuthorizationCheckResponseDto>(cancellationToken: cancellationToken)
                ?? throw new ServiceUnavailableException("Respuesta inválida del servicio de consentimientos.");

            var isGranted = string.Equals(dto.Decision, "GRANTED", StringComparison.OrdinalIgnoreCase);
            var allowedCategories = (dto.AllowedCategories ?? [])
                .Select(TryParseCategory)
                .Where(c => c.HasValue)
                .Select(c => c!.Value)
                .ToList();

            return new AuthorizationCheckResult(
                IsGranted: isGranted,
                LegalBasis: dto.LegalBasis,
                ConsentId: dto.ConsentId,
                EmergencyAccessId: dto.EmergencyAccessId,
                AllowedCategories: allowedCategories,
                DenialReason: dto.DenialReason);
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(
                ex,
                "Consent service unreachable during authorization check for actor {ActorId} and patient {PatientId}. CorrelationId: {CorrelationId}",
                actorId,
                patientId,
                correlationId);
            throw new ServiceUnavailableException("Servicio de consentimientos no disponible.", ex);
        }
    }

    public async Task<Guid> RecordAccessAsync(
        RecordAccessInput input,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var token = await _tokenProvider.GetAccessTokenAsync(correlationId, cancellationToken);

        using var request = new HttpRequestMessage(HttpMethod.Post, "/internal/v1/access-records")
        {
            Content = JsonContent.Create(new
            {
                actorId = input.ActorId,
                role = input.Role,
                patientId = input.PatientId,
                category = ToContractCategory(input.Category),
                resourceDescription = input.ResourceDescription,
                resourceIds = input.ResourceIds,
                legalBasis = input.LegalBasis,
                consentId = input.ConsentId,
                emergencyAccessId = input.EmergencyAccessId
            })
        };
        request.Headers.Authorization = new AuthenticationHeaderValue("Bearer", token);
        if (!string.IsNullOrWhiteSpace(correlationId))
        {
            request.Headers.TryAddWithoutValidation("X-Correlation-Id", correlationId);
        }

        try
        {
            using var response = await _httpClient.SendAsync(request, cancellationToken);
            if (response.StatusCode != HttpStatusCode.Created)
            {
                _logger.LogError(
                    "Access audit recording failed with {StatusCode} for actor {ActorId} and patient {PatientId}. Rejecting clinical query. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    input.ActorId,
                    input.PatientId,
                    correlationId);
                throw new ServiceUnavailableException("No se pudo confirmar el registro de auditoría de acceso.");
            }

            var dto = await response.Content.ReadFromJsonAsync<RecordAccessResponseDto>(cancellationToken: cancellationToken)
                ?? throw new ServiceUnavailableException("Respuesta inválida al registrar auditoría de acceso.");

            return dto.RecordId;
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(
                ex,
                "Consent service unreachable during access audit for actor {ActorId} and patient {PatientId}. Rejecting clinical query. CorrelationId: {CorrelationId}",
                input.ActorId,
                input.PatientId,
                correlationId);
            throw new ServiceUnavailableException("No se pudo confirmar el registro de auditoría de acceso.", ex);
        }
    }

    public static string ToContractCategory(ClinicalCategory category) => category switch
    {
        ClinicalCategory.Allergies => "ALLERGIES",
        ClinicalCategory.Conditions => "CONDITIONS",
        ClinicalCategory.Medications => "MEDICATIONS",
        ClinicalCategory.Observations => "OBSERVATIONS",
        ClinicalCategory.Encounters => "ENCOUNTERS",
        ClinicalCategory.Documents => "DOCUMENTS",
        _ => "ALLERGIES"
    };

    private static ClinicalCategory? TryParseCategory(string value) => value?.ToUpperInvariant() switch
    {
        "ALLERGIES" => ClinicalCategory.Allergies,
        "CONDITIONS" => ClinicalCategory.Conditions,
        "MEDICATIONS" => ClinicalCategory.Medications,
        "OBSERVATIONS" => ClinicalCategory.Observations,
        "ENCOUNTERS" => ClinicalCategory.Encounters,
        "DOCUMENTS" => ClinicalCategory.Documents,
        _ => null
    };

    private sealed class AuthorizationCheckResponseDto
    {
        [JsonPropertyName("decision")]
        public string Decision { get; set; } = string.Empty;

        [JsonPropertyName("legalBasis")]
        public string? LegalBasis { get; set; }

        [JsonPropertyName("consentId")]
        public Guid? ConsentId { get; set; }

        [JsonPropertyName("emergencyAccessId")]
        public Guid? EmergencyAccessId { get; set; }

        [JsonPropertyName("allowedCategories")]
        public List<string>? AllowedCategories { get; set; }

        [JsonPropertyName("denialReason")]
        public string? DenialReason { get; set; }
    }

    private sealed class RecordAccessResponseDto
    {
        [JsonPropertyName("recordId")]
        public Guid RecordId { get; set; }
    }
}
