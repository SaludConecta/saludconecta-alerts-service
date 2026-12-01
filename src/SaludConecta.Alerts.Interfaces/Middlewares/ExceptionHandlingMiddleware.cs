using System.Text.Json;
using SaludConecta.Alerts.Domain.Exceptions;

namespace SaludConecta.Alerts.Interfaces.Middlewares;

public sealed class ExceptionHandlingMiddleware
{
    private static readonly JsonSerializerOptions JsonOptions = new(JsonSerializerDefaults.Web);
    private readonly RequestDelegate _next;
    private readonly ILogger<ExceptionHandlingMiddleware> _logger;

    public ExceptionHandlingMiddleware(RequestDelegate next, ILogger<ExceptionHandlingMiddleware> logger)
    {
        _next = next;
        _logger = logger;
    }

    public async Task InvokeAsync(HttpContext context)
    {
        try
        {
            await _next(context);
        }
        catch (Exception ex)
        {
            await WriteProblemDetailsAsync(context, ex);
        }
    }

    private async Task WriteProblemDetailsAsync(HttpContext context, Exception exception)
    {
        var correlationId = context.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var value)
            ? value?.ToString() ?? Guid.NewGuid().ToString("D")
            : Guid.NewGuid().ToString("D");

        var (status, type, title, detail, errors) = exception switch
        {
            DomainValidationException validationEx => (
                StatusCodes.Status400BadRequest,
                "https://saludconecta.pe/errors/validation-error",
                "Solicitud inválida",
                validationEx.Message,
                validationEx.Errors.Count > 0 ? validationEx.Errors : null),

            ForbiddenException forbiddenEx => (
                StatusCodes.Status403Forbidden,
                "https://saludconecta.pe/errors/forbidden",
                "Acceso denegado",
                forbiddenEx.Message,
                (IReadOnlyDictionary<string, string[]>?)null),

            NotFoundException notFoundEx => (
                StatusCodes.Status404NotFound,
                "https://saludconecta.pe/errors/not-found",
                "Recurso no encontrado",
                notFoundEx.Message,
                (IReadOnlyDictionary<string, string[]>?)null),

            ServiceUnavailableException unavailableEx => (
                StatusCodes.Status503ServiceUnavailable,
                "https://saludconecta.pe/errors/service-unavailable",
                "Servicio no disponible",
                unavailableEx.Message,
                (IReadOnlyDictionary<string, string[]>?)null),

            _ => (
                StatusCodes.Status500InternalServerError,
                "https://saludconecta.pe/errors/internal-server-error",
                "Error interno del servidor",
                "Ocurrió un error inesperado al procesar la solicitud.",
                (IReadOnlyDictionary<string, string[]>?)null)
        };

        if (status >= 500)
        {
            _logger.LogError(exception, "Unhandled exception ({StatusCode}). CorrelationId: {CorrelationId}", status, correlationId);
        }
        else
        {
            _logger.LogWarning("Request failed with {StatusCode}: {Title}. CorrelationId: {CorrelationId}", status, title, correlationId);
        }

        context.Response.StatusCode = status;
        context.Response.ContentType = "application/problem+json";

        var payload = new Dictionary<string, object?>
        {
            ["type"] = type,
            ["title"] = title,
            ["status"] = status,
            ["detail"] = detail,
            ["instance"] = context.Request.Path.Value,
            ["correlationId"] = correlationId
        };

        if (errors is not null)
        {
            payload["errors"] = errors;
        }

        await context.Response.WriteAsync(JsonSerializer.Serialize(payload, JsonOptions));
    }
}
