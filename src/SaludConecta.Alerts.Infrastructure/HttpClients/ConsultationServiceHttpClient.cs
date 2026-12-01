using System.Net.Http.Headers;
using System.Net.Http.Json;
using System.Text.Json.Serialization;
using Microsoft.Extensions.Logging;
using SaludConecta.Alerts.Application.Ports;
using SaludConecta.Alerts.Domain.Exceptions;

namespace SaludConecta.Alerts.Infrastructure.HttpClients;

public sealed class ConsultationServiceHttpClient : IConsultationServiceClient
{
    private readonly HttpClient _httpClient;
    private readonly IServiceTokenProvider _tokenProvider;
    private readonly ILogger<ConsultationServiceHttpClient> _logger;

    public ConsultationServiceHttpClient(
        HttpClient httpClient,
        IServiceTokenProvider tokenProvider,
        ILogger<ConsultationServiceHttpClient> logger)
    {
        _httpClient = httpClient;
        _tokenProvider = tokenProvider;
        _logger = logger;
    }

    public async Task<IReadOnlyList<ClinicalEvidenceItemDto>> GetClinicalEvidenceAsync(
        Guid patientId,
        IReadOnlyCollection<Guid> resourceIds,
        string correlationId,
        CancellationToken cancellationToken = default)
    {
        if (resourceIds.Count == 0)
            return [];

        var token = await _tokenProvider.GetAccessTokenAsync(correlationId, cancellationToken);
        var idsParam = string.Join(",", resourceIds.Select(id => id.ToString("D")));

        using var request = new HttpRequestMessage(
            HttpMethod.Get,
            $"/internal/v1/patients/{patientId:D}/clinical-evidence?resourceIds={Uri.EscapeDataString(idsParam)}");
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
                    "Consultation service returned {StatusCode} while fetching clinical evidence for patient {PatientId}. CorrelationId: {CorrelationId}",
                    (int)response.StatusCode,
                    patientId,
                    correlationId);
                throw new ServiceUnavailableException("No se pudo obtener la evidencia clínica de la alerta.");
            }

            var items = await response.Content.ReadFromJsonAsync<List<ClinicalEvidenceResponseDto>>(cancellationToken: cancellationToken)
                ?? [];

            return items.Select(item => new ClinicalEvidenceItemDto(
                ResourceId: item.ResourceId,
                ResourceType: item.ResourceType,
                Display: item.Display,
                Value: item.Value,
                Date: item.Date,
                Provenance: new ProvenanceDto(
                    SourceId: item.Provenance.SourceId,
                    EstablishmentId: item.Provenance.EstablishmentId,
                    EstablishmentName: item.Provenance.EstablishmentName,
                    RecordedAt: item.Provenance.RecordedAt,
                    Author: item.Provenance.Author,
                    ValidationStatus: item.Provenance.ValidationStatus))).ToList();
        }
        catch (HttpRequestException ex)
        {
            _logger.LogError(
                ex,
                "Consultation service unreachable while fetching clinical evidence for patient {PatientId}. CorrelationId: {CorrelationId}",
                patientId,
                correlationId);
            throw new ServiceUnavailableException("Servicio de consulta clínica no disponible.", ex);
        }
    }

    private sealed class ClinicalEvidenceResponseDto
    {
        [JsonPropertyName("resourceId")]
        public Guid ResourceId { get; set; }

        [JsonPropertyName("resourceType")]
        public string ResourceType { get; set; } = string.Empty;

        [JsonPropertyName("display")]
        public string Display { get; set; } = string.Empty;

        [JsonPropertyName("value")]
        public string? Value { get; set; }

        [JsonPropertyName("date")]
        public DateTimeOffset? Date { get; set; }

        [JsonPropertyName("provenance")]
        public ProvenanceResponseDto Provenance { get; set; } = new();
    }

    private sealed class ProvenanceResponseDto
    {
        [JsonPropertyName("sourceId")]
        public string SourceId { get; set; } = string.Empty;

        [JsonPropertyName("establishmentId")]
        public string? EstablishmentId { get; set; }

        [JsonPropertyName("establishmentName")]
        public string EstablishmentName { get; set; } = string.Empty;

        [JsonPropertyName("recordedAt")]
        public DateTimeOffset? RecordedAt { get; set; }

        [JsonPropertyName("author")]
        public string? Author { get; set; }

        [JsonPropertyName("validationStatus")]
        public string? ValidationStatus { get; set; }
    }
}
