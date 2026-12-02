using System.IdentityModel.Tokens.Jwt;
using System.Security.Claims;
using System.Security.Cryptography;
using Microsoft.IdentityModel.Tokens;
using SaludConecta.Alerts.Interfaces.Auth;

namespace SaludConecta.Alerts.IntegrationTests.Fixtures;

public sealed class TestJwksSigningKeyProvider : IJwksSigningKeyProvider, IDisposable
{
    private readonly RSA _rsa;
    public RsaSecurityKey SecurityKey { get; }

    public TestJwksSigningKeyProvider()
    {
        _rsa = RSA.Create(2048);
        SecurityKey = new RsaSecurityKey(_rsa) { KeyId = "test-key-1" };
    }

    public IReadOnlyCollection<SecurityKey> GetSigningKeys() => [SecurityKey];

    public string CreateToken(Guid accountId, string role, Guid? establishmentId = null, Guid? patientId = null)
    {
        var claims = new List<Claim>
        {
            new("sub", accountId.ToString("D")),
            new("role", role),
            new("sid", Guid.NewGuid().ToString("D"))
        };

        if (establishmentId.HasValue)
            claims.Add(new Claim("establishmentId", establishmentId.Value.ToString("D")));

        if (patientId.HasValue)
            claims.Add(new Claim("patientId", patientId.Value.ToString("D")));

        var credentials = new SigningCredentials(SecurityKey, SecurityAlgorithms.RsaSha256);
        var token = new JwtSecurityToken(
            issuer: "saludconecta-iam",
            audience: "saludconecta-api",
            claims: claims,
            notBefore: DateTime.UtcNow.AddMinutes(-1),
            expires: DateTime.UtcNow.AddMinutes(10),
            signingCredentials: credentials);

        return new JwtSecurityTokenHandler().WriteToken(token);
    }

    public void Dispose() => _rsa.Dispose();
}
