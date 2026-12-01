using System.Security.Cryptography;
using System.Text;

namespace GitHubDevOpsLink.Services;

// Encrypts access tokens for the configuration files with DPAPI, so they can only be read by the same Windows user on the same machine.
public static class TokenProtector
{
    private const string Prefix = "dpapi:";

    public static bool IsProtected(string? value) => value?.StartsWith(Prefix, StringComparison.Ordinal) == true;

    public static string? Protect(string? token)
    {
        if (string.IsNullOrEmpty(token) || IsProtected(token))
        {
            return token;
        }

        byte[] encrypted = ProtectedData.Protect(Encoding.UTF8.GetBytes(token), optionalEntropy: null, DataProtectionScope.CurrentUser);
        return Prefix + Convert.ToBase64String(encrypted);
    }

    // A value without the prefix is a token from before encryption was added and is returned as it is
    // Returns null when the value cannot be decrypted (for example a file copied from another user or machine)
    public static string? Unprotect(string? value)
    {
        if (!IsProtected(value))
        {
            return value;
        }

        try
        {
            byte[] decrypted = ProtectedData.Unprotect(Convert.FromBase64String(value![Prefix.Length..]), optionalEntropy: null, DataProtectionScope.CurrentUser);
            return Encoding.UTF8.GetString(decrypted);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException)
        {
            return null;
        }
    }
}
