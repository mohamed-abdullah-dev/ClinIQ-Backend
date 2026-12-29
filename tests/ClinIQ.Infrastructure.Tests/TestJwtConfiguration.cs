using System.Diagnostics;
using System.Security.Cryptography;
using Microsoft.Extensions.Configuration;

namespace ClinIQ.Infrastructure.Tests;

internal static class TestJwtConfiguration
{
    internal static IConfigurationBuilder WithTestJwt(this IConfigurationBuilder builder) =>
        builder.AddInMemoryCollection(new Dictionary<string, string?>
        {
            ["Auth:JwtAccess:Issuer"] = "ClinIQ.Tests",
            ["Auth:JwtAccess:Audience"] = "ClinIQ.Tests.API",
            ["Auth:JwtAccess:SigningKey"] = NewKey()
        });

    internal static void UseTestJwt(this ProcessStartInfo start)
    {
        start.Environment["Auth__JwtAccess__Issuer"] = "ClinIQ.Tests";
        start.Environment["Auth__JwtAccess__Audience"] = "ClinIQ.Tests.API";
        start.Environment["Auth__JwtAccess__SigningKey"] = NewKey();
    }

    private static string NewKey() => Convert.ToBase64String(RandomNumberGenerator.GetBytes(32));
}
