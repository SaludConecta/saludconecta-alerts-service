using System.Text.Json;
using Microsoft.AspNetCore.Authentication.JwtBearer;
using Microsoft.EntityFrameworkCore;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SaludConecta.Alerts.Infrastructure;
using SaludConecta.Alerts.Infrastructure.Configuration;
using SaludConecta.Alerts.Infrastructure.Persistence;
using SaludConecta.Alerts.Interfaces.Auth;
using SaludConecta.Alerts.Interfaces.Middlewares;

var builder = WebApplication.CreateBuilder(args);

builder.Services.AddControllers();
builder.Services.AddOpenApi();
builder.Services.AddAlertsInfrastructure(builder.Configuration);

builder.Services.AddHttpClient<JwksSigningKeyProvider>(client =>
{
    client.Timeout = TimeSpan.FromSeconds(10);
});
builder.Services.AddSingleton<IJwksSigningKeyProvider>(sp => sp.GetRequiredService<JwksSigningKeyProvider>());

builder.Services
    .AddAuthentication(JwtBearerDefaults.AuthenticationScheme)
    .AddJwtBearer();

builder.Services
    .AddOptions<JwtBearerOptions>(JwtBearerDefaults.AuthenticationScheme)
    .Configure<IJwksSigningKeyProvider, IOptions<AuthOptions>>((options, keyProvider, authOptionsAccessor) =>
    {
        var authOptions = authOptionsAccessor.Value;
        options.MapInboundClaims = false;
        options.TokenValidationParameters = new TokenValidationParameters
        {
            ValidateIssuer = true,
            ValidIssuer = authOptions.Issuer,
            ValidateAudience = true,
            ValidAudience = authOptions.Audience,
            ValidateLifetime = true,
            ValidateIssuerSigningKey = true,
            IssuerSigningKeyResolver = (_, _, _, _) => keyProvider.GetSigningKeys(),
            NameClaimType = "sub",
            RoleClaimType = "role",
            ClockSkew = TimeSpan.FromSeconds(30)
        };

        options.Events = new JwtBearerEvents
        {
            OnChallenge = async context =>
            {
                context.HandleResponse();
                var correlationId = context.HttpContext.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var cid)
                    ? cid?.ToString() ?? Guid.NewGuid().ToString("D")
                    : Guid.NewGuid().ToString("D");

                context.Response.StatusCode = StatusCodes.Status401Unauthorized;
                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    type = "https://saludconecta.pe/errors/unauthorized",
                    title = "No autenticado",
                    status = StatusCodes.Status401Unauthorized,
                    detail = "Se requiere un token de acceso válido.",
                    instance = context.Request.Path.Value,
                    correlationId
                }));
            },
            OnForbidden = async context =>
            {
                var correlationId = context.HttpContext.Items.TryGetValue(CorrelationIdMiddleware.HeaderName, out var cid)
                    ? cid?.ToString() ?? Guid.NewGuid().ToString("D")
                    : Guid.NewGuid().ToString("D");

                context.Response.StatusCode = StatusCodes.Status403Forbidden;
                context.Response.ContentType = "application/problem+json";
                await context.Response.WriteAsync(JsonSerializer.Serialize(new
                {
                    type = "https://saludconecta.pe/errors/forbidden",
                    title = "Acceso denegado",
                    status = StatusCodes.Status403Forbidden,
                    detail = "No cuenta con el rol requerido para acceder a este recurso.",
                    instance = context.Request.Path.Value,
                    correlationId
                }));
            }
        };
    });

builder.Services.AddAuthorizationBuilder()
    .AddPolicy("ProfessionalOnly", policy => policy.RequireClaim("role", "PROFESSIONAL"));

var app = builder.Build();

using (var scope = app.Services.CreateScope())
{
    var dbContext = scope.ServiceProvider.GetRequiredService<AlertsDbContext>();
    if (dbContext.Database.IsRelational())
    {
        dbContext.Database.Migrate();
    }
}

app.UseMiddleware<CorrelationIdMiddleware>();
app.UseMiddleware<ExceptionHandlingMiddleware>();

app.UseAuthentication();
app.UseAuthorization();

app.MapOpenApi();
app.UseSwaggerUI(options =>
{
    options.SwaggerEndpoint("/openapi/v1.json", "SaludConecta Alerts API v1");
    options.RoutePrefix = "swagger";
});

app.MapGet("/health", () => Results.Ok(new { status = "healthy", service = "alerts-service" }));
app.MapControllers();

app.Run();

public partial class Program { }
