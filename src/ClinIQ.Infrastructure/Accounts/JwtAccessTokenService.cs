using System.Text.Json;
using ClinIQ.Domain.Accounts;
using Microsoft.Extensions.Options;
using Microsoft.IdentityModel.JsonWebTokens;
using Microsoft.IdentityModel.Tokens;

namespace ClinIQ.Infrastructure.Accounts;

public sealed class JwtAccessTokenService
{
    private const string AccessTokenType = "at+jwt";
    private const int MaxTokenLength = 2048;

    private readonly JwtAccessTokenOptions _options;
    private readonly SigningCredentials _signing;
    private readonly TokenValidationParameters _validation;
    private readonly JsonWebTokenHandler _handler = new() { MaximumTokenSizeInBytes = MaxTokenLength };

    public JwtAccessTokenService(IOptions<JwtAccessTokenOptions> options, TimeProvider clock)
    {
        _options = options.Value;
        var key = new SymmetricSecurityKey(Convert.FromBase64String(_options.SigningKey));
        _signing = new SigningCredentials(key, SecurityAlgorithms.HmacSha256);
        _validation = new TokenValidationParameters
        {
            IssuerSigningKey = key,
            ValidateIssuerSigningKey = true,
            RequireSignedTokens = true,
            ValidAlgorithms = [SecurityAlgorithms.HmacSha256],
            ValidTypes = [AccessTokenType],
            ValidateIssuer = true,
            ValidIssuer = _options.Issuer,
            ValidateAudience = true,
            ValidAudience = _options.Audience,
            IgnoreTrailingSlashWhenValidatingAudience = false,
            RequireExpirationTime = true,
            ValidateLifetime = true,
            ClockSkew = TimeSpan.Zero,
            LifetimeValidator = (notBefore, expires, _, _) =>
            {
                var now = clock.GetUtcNow().UtcDateTime;
                return notBefore <= now && now < expires;
            }
        };
    }

    public string Issue(AuthSession session, string generation, DateTimeOffset now)
    {
        var token = _handler.CreateToken(new SecurityTokenDescriptor
        {
            Issuer = _options.Issuer,
            Audience = _options.Audience,
            TokenType = AccessTokenType,
            SigningCredentials = _signing,
            IssuedAt = now.UtcDateTime,
            NotBefore = now.UtcDateTime,
            Expires = AccessExpiry(session.AccessExpiresAtUtc).UtcDateTime,
            Claims = new Dictionary<string, object>
            {
                ["sub"] = session.UserId.ToString("N"),
                ["sid"] = session.Id.ToString("N"),
                ["client"] = session.Client.ToString(),
                ["jti"] = generation
            }
        });
        if (token.Length > MaxTokenLength)
            throw new InvalidOperationException("JWT access token exceeds the supported size.");

        return token;
    }

    // JWT NumericDate uses whole seconds. Round down so the token never outlives the SQL deadline.
    internal static DateTimeOffset AccessExpiry(DateTimeOffset storedExpiry) =>
        DateTimeOffset.FromUnixTimeSeconds(storedExpiry.ToUnixTimeSeconds());

    public async Task<JwtAccessIdentity?> ValidateAsync(string token)
    {
        if (string.IsNullOrEmpty(token) || token.Length > MaxTokenLength)
            return null;

        var result = await _handler.ValidateTokenAsync(token, _validation);
        if (!result.IsValid || result.SecurityToken is not JsonWebToken jwt || jwt.IsEncrypted)
            return null;

        // IdentityModel projects JSON fields into claims. Check the signed JSON to reject ambiguous
        // names and enforce the exact field types used by ClinIQ.
        try
        {
            using var document = JsonDocument.Parse(Base64UrlEncoder.DecodeBytes(jwt.EncodedPayload));
            var fields = new Dictionary<string, JsonElement>(StringComparer.Ordinal);
            foreach (var field in document.RootElement.EnumerateObject())
                if (!fields.TryAdd(field.Name, field.Value)) return null;

            if (!TryId(fields, "sub", out var userId) || !TryId(fields, "sid", out var sessionId) ||
                !TryString(fields, "client", out var clientText) ||
                !TryString(fields, "jti", out var generation) || !SessionSecrets.IsSecret(generation) ||
                !TryNumericDate(fields, "iat", out var issuedAt) ||
                !TryNumericDate(fields, "nbf", out var notBefore) ||
                !TryNumericDate(fields, "exp", out var expires) ||
                issuedAt != notBefore || expires <= notBefore)
                return null;

            var client = clientText switch
            {
                nameof(SessionClient.Web) => SessionClient.Web,
                nameof(SessionClient.Mobile) => SessionClient.Mobile,
                _ => (SessionClient?)null
            };
            return client is { } kind ? new JwtAccessIdentity(userId, sessionId, kind, generation) : null;
        }
        catch (JsonException)
        {
            return null;
        }
    }

    private static bool TryId(Dictionary<string, JsonElement> fields, string name, out Guid id)
    {
        id = default;
        return TryString(fields, name, out var value) && Guid.TryParseExact(value, "N", out id) && id != Guid.Empty;
    }

    private static bool TryString(Dictionary<string, JsonElement> fields, string name, out string value)
    {
        if (fields.TryGetValue(name, out var field) && field.ValueKind == JsonValueKind.String)
        {
            value = field.GetString()!;
            return true;
        }

        value = "";
        return false;
    }

    private static bool TryNumericDate(Dictionary<string, JsonElement> fields, string name, out long value)
    {
        value = default;
        return fields.TryGetValue(name, out var field) && field.ValueKind == JsonValueKind.Number &&
            field.TryGetInt64(out value);
    }
}

public sealed record JwtAccessIdentity(Guid UserId, Guid SessionId, SessionClient Client, string Generation);
