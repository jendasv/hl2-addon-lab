using System.Security.Cryptography;
using System.Text;

namespace AddonLab.Host.Settings;

/// <summary>DPAPI (CurrentUser) protection of API keys stored in <see cref="AppSettings.Secrets"/> (ADR-8).</summary>
public static class SecretProtector
{
    // Fixed entropy separates our blobs from other DPAPI users of the same account.
    private static readonly byte[] Entropy = Encoding.UTF8.GetBytes("AddonLab.Settings.v1");

    public static string Protect(string plain)
    {
        ArgumentNullException.ThrowIfNull(plain);
        var blob = ProtectedData.Protect(Encoding.UTF8.GetBytes(plain), Entropy, DataProtectionScope.CurrentUser);
        return Convert.ToBase64String(blob);
    }

    public static string Unprotect(string protectedBase64)
    {
        ArgumentNullException.ThrowIfNull(protectedBase64);
        var plain = ProtectedData.Unprotect(Convert.FromBase64String(protectedBase64), Entropy, DataProtectionScope.CurrentUser);
        return Encoding.UTF8.GetString(plain);
    }

    public static void SetSecret(this AppSettings settings, string name, string? plain)
    {
        ArgumentNullException.ThrowIfNull(settings);
        if (string.IsNullOrEmpty(plain))
        {
            settings.Secrets.Remove(name);
        }
        else
        {
            settings.Secrets[name] = Protect(plain);
        }
    }

    public static string? GetSecret(this AppSettings settings, string name)
    {
        ArgumentNullException.ThrowIfNull(settings);
        return settings.Secrets.TryGetValue(name, out var value) ? Unprotect(value) : null;
    }
}
