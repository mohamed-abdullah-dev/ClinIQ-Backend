namespace ClinIQ.Infrastructure.Accounts;

public sealed class JwtAccessTokenOptions
{
    public const string SectionName = "Auth:JwtAccess";

    public string Issuer { get; init; } = "";
    public string Audience { get; init; } = "";
    public string SigningKey { get; init; } = "";

    internal static bool IsValid(JwtAccessTokenOptions options)
    {
        if (string.IsNullOrWhiteSpace(options.Issuer) || string.IsNullOrWhiteSpace(options.Audience) ||
            string.IsNullOrWhiteSpace(options.SigningKey))
            return false;

        try
        {
            return Convert.FromBase64String(options.SigningKey).Length >= 32;
        }
        catch (FormatException)
        {
            return false;
        }
    }
}
