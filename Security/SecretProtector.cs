using System.Security.Cryptography;
using System.Text;

namespace TrafficChecker.Security;

/// <summary>
/// Encrypts and decrypts sensitive secrets (e.g., API keys) using Windows DPAPI
/// scoped to the current Windows user account.
/// </summary>
public static class SecretProtector
{
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("TrafficChecker.DPAPI.v1.Entropy");

    public static string Protect(string? plainText)
    {
        if (string.IsNullOrWhiteSpace(plainText))
        {
            return string.Empty;
        }

        byte[] plainBytes = Encoding.UTF8.GetBytes(plainText.Trim());
        byte[] cipherBytes = ProtectedData.Protect(plainBytes, Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(cipherBytes);
    }

    public static string Unprotect(string? base64CipherText)
    {
        if (string.IsNullOrWhiteSpace(base64CipherText))
        {
            return string.Empty;
        }

        try
        {
            byte[] cipherBytes = Convert.FromBase64String(base64CipherText.Trim());
            byte[] plainBytes = ProtectedData.Unprotect(cipherBytes, Entropy, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(plainBytes);
        }
        catch (FormatException)
        {
            return string.Empty;
        }
        catch (CryptographicException)
        {
            return string.Empty;
        }
    }
}
