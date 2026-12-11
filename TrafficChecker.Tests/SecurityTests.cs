using TrafficChecker.Security;
using Xunit;

namespace TrafficChecker.Tests;

public class SecurityTests
{
    [Fact]
    public void SecretProtector_RoundTrip_EncryptsAndDecrypts()
    {
        const string secret = "MySuperSecretTomTomKey_12345";
        string cipher = SecretProtector.Protect(secret);

        Assert.False(string.IsNullOrWhiteSpace(cipher));
        Assert.NotEqual(secret, cipher);
        Assert.DoesNotContain(secret, cipher);

        string decrypted = SecretProtector.Unprotect(cipher);
        Assert.Equal(secret, decrypted);
    }

    [Fact]
    public void SecurityGuard_RedactSecrets_MasksQueryAndKnownSecret()
    {
        const string fakeKey = "TT_SECRET_998877";
        string raw = $"GET https://api.tomtom.com/routing/1/calculateRoute/25,121:25,121/json?key={fakeKey}&traffic=true failed with {fakeKey}";

        string redacted = SecurityGuard.RedactSecrets(raw, fakeKey);

        Assert.DoesNotContain(fakeKey, redacted);
        Assert.Contains("***REDACTED***", redacted);
    }

    [Theory]
    [InlineData("25.0478,121.5170", true)]
    [InlineData("-90,180", true)]
    [InlineData("91.0,121.5", false)]
    [InlineData("25.0,181.0", false)]
    [InlineData("25.0; DROP TABLE", false)]
    [InlineData("NaN,121.5", false)]
    public void SecurityGuard_TryParseCoordinates_ValidatesStrictly(string input, bool expectedValid)
    {
        bool ok = SecurityGuard.TryParseCoordinates(input, out _, out _);
        Assert.Equal(expectedValid, ok);
    }

    [Theory]
    [InlineData("https://www.google.com/maps/dir/?api=1&origin=25,121&destination=25,122", true)]
    [InlineData("https://developer.tomtom.com/", true)]
    [InlineData("http://www.google.com/maps", false)]
    [InlineData("https://evil.example.com/maps", false)]
    [InlineData("https://user@www.google.com/maps", false)]
    [InlineData("javascript:alert(1)", false)]
    [InlineData("file:///C:/Windows/System32/cmd.exe", false)]
    public void SecurityGuard_IsAllowedExternalUrl_EnforcesHttpsAllowlist(string url, bool expected)
    {
        Assert.Equal(expected, SecurityGuard.IsAllowedExternalUrl(url));
    }
}
