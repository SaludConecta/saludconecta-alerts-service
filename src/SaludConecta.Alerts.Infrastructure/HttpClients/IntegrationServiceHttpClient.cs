using System.Globalization;
using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Exceptions;
using SaludConecta.Alerts.Domain.Rules;

namespace SaludConecta.Alerts.Infrastructure.HttpClients;

public sealed class IntegrationServiceHttpClient : IIntegrationServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly IServiceTokenProvider _tokenProvider;
    private readonly ILogger<IntegrationServiceHttpClient> _logger;

    public IntegrationServiceHttpClient(
        HttpClient httpClient,
        IServiceTokenProvider tokenProvider,
        ILogger<IntegrationServiceHttpClient> logger)
    {
        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyCollection<NormalizedClinicalResource>> GetIntegratedResourcesAsync(
        Guid patientId,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        var token = await _tokenProvider.GetAccessTokenAsync(correlationId, cancellationToken);

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/internal/v1/patients/{patientId:D}/integrated-resources");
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
                    "Integration service returned {StatusCode} for patient {PatientId}. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    patientId,
                    correlationId);
                throw new ServiceUnavailableException("No se pudo obtener los recursos integrados del paciente.");
            }

            var items = await response.Content.ReadFromJsonAsync<List<IntegratedResourceDto>>(cancellationToken: cancellationToken)
                ?? [];

            return items.Select(MapToDomain).ToList();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(
                ex,
                "Integration service unreachable for patient {PatientId}. CorrelationId: {CorrelationId}",
                patientId,
                correlationId);
            throw new ServiceUnavailableException("Servicio de integración no disponible.", ex);
        }
    }

    private static NormalizedClinicalResource MapToDomain(IntegratedResourceDto dto)
    {
        var content = dto.Content;

        return new NormalizedClinicalResource(
            ResourceId: dto.ResourceId,
            ResourceType: dto.ResourceType,
            SourceId: dto.SourceKey.SourceId,
            FhirId: dto.SourceKey.FhirId,
            VersionId: dto.SourceKey.VersionId,
            Code: GetString(content, "code"),
            System: GetString(content, "system"),
            Display: GetString(content, "display") ?? GetString(content, "substance") ?? GetString(content, "description") ?? GetString(content, "name"),
            ClinicalStatus: GetString(content, "clinicalStatus"),
            Status: GetString(content, "status"),
            IngredientCodes: GetStringArray(content, "ingredientCodes"),
            NumericValue: GetDecimal(content, "value"),
            ReferenceLow: GetDecimal(content, "referenceLow"),
            ReferenceHigh: GetDecimal(content, "referenceHigh"),
            Interpretation: GetString(content, "interpretation"),
            EffectiveAt: GetDateTimeOffset(content, "effectiveAt"),
            RecordedAt: GetDateTimeOffset(content, "recordedAt"),
            OnsetDate: GetString(content, "onsetDate"));
    }

    private static string? GetString(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var prop))
            return null;

        return prop.ValueKind == JsonValueKind.String ? prop.GetString() : null;
    }

    private static IReadOnlyCollection<string> GetStringArray(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object
            || !element.TryGetProperty(propertyName, out var prop)
            || prop.ValueKind != JsonValueKind.Array)
        {
            return [];
        }

        var list = new List<string>();
        foreach (var item in prop.EnumerateArray())
        {
            if (item.ValueKind == JsonValueKind.String && !string.IsNullOrWhiteSpace(item.GetString()))
            {
                list.Add(item.GetString()!);
            }
        }

        return list;
    }

    private static decimal? GetDecimal(JsonElement element, string propertyName)
    {
        if (element.ValueKind != JsonValueKind.Object || !element.TryGetProperty(propertyName, out var prop))
            return null;

        if (prop.ValueKind == JsonValueKind.Number && prop.TryGetDecimal(out var dec))
            return dec;

        if (prop.ValueKind == JsonValueKind.String
            && decimal.TryParse(prop.GetString(), NumberStyles.Any, CultureInfo.InvariantCulture, out var parsed))
            return parsed;

        return null;
    }

    private static DateTimeOffset? GetDateTimeOffset(JsonElement element, string propertyName)
    {
        var str = GetString(element, propertyName);
        if (string.IsNullOrWhiteSpace(str))
            return null;

        return DateTimeOffset.TryParse(str, CultureInfo.InvariantCulture, DateTimeStyles.AssumeUniversal, out var dt)
            ? dt
            : null;
    }

    private sealed class IntegratedResourceDto
    {
        [JsonPropertyName("resourceId")]
        public Guid ResourceId { get; set; }

        [JsonPropertyName("resourceType")]
        public string ResourceType { get; set; } = string.Empty;

        [JsonPropertyName("sourceKey")]
        public SourceKeyDto SourceKey { get; set; } = new();

        [JsonPropertyName("content")]
        public JsonElement Content { get; set; }
    }

    private sealed class SourceKeyDto
    {
        [JsonPropertyName("sourceId")]
        public string SourceId { get; set; } = string.Empty;

        [JsonPropertyName("fhirId")]
        public string FhirId { get; set; } = string.Empty;

        [JsonPropertyName("versionId")]
        public string VersionId { get; set; } = string.Empty;
    }
}
