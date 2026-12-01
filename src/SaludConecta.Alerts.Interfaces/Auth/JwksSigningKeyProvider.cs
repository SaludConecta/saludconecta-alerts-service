using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.Tokens;
using SaludConecta.Alerts.Infrastructure.Configuration;

namespace SaludConecta.Alerts.Interfaces.Auth;

public interface IJwksSigningKeyProvider
{
    IReadOnlyCollection<SecurityKey> GetSigningKeys();
}

public sealed class JwksSigningKeyProvider : IJwksSigningKeyProvider
{
    private readonly HttpClient _httpClient;
    private readonly AuthOptions _authOptions;
    private readonly ILogger<JwksSigningKeyProvider> _logger;
    private readonly object _syncLock = new();

    private IReadOnlyCollection<SecurityKey> _cachedKeys = [];
    private DateTimeOffset _expiresAt = DateTimeOffset.MinValue;

    public JwksSigningKeyProvider(
        HttpClient httpClient,
        IOptions<AuthOptions> authOptions,
        ILogger<JwksSigningKeyProvider> logger)
    {
        _httpClient = httpClient;
        _authOptions = authOptions.Value;
        _logger = logger;
    }

    public IReadOnlyCollection<SecurityKey> GetSigningKeys()
    {
        if (_cachedKeys.Count > 0 && DateTimeOffset.UtcNow < _expiresAt)
        {
            return _cachedKeys;
        }

        lock (_syncLock)
        {
            if (_cachedKeys.Count > 0 && DateTimeOffset.UtcNow < _expiresAt)
            {
                return _cachedKeys;
            }

            try
            {
                var json = _httpClient.GetStringAsync(_authOptions.JwksUrl).GetAwaiter().GetResult();
                var jwks = new JsonWebKeySet(json);
                var keys = jwks.GetSigningKeys().ToList();

                _cachedKeys = keys;
                _expiresAt = DateTimeOffset.UtcNow.AddMinutes(5);
                return _cachedKeys;
            }
            catch (Exception ex)
            {
                _logger.LogError(ex, "Failed to retrieve JWKS from {JwksUrl}.", _authOptions.JwksUrl);
                return _cachedKeys;
            }
        }
    }
}
