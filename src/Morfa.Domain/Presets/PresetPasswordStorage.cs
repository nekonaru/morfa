// At-rest protection for preset PDF passwords: DPAPI on Windows, unchanged elsewhere.

using System.Security.Cryptography;
using System.Text;

namespace Morfa.Domain.Presets;

/// <summary>
/// Converts presets between their in-memory form (plaintext <see cref="PdfOptions.Password"/>) and their stored
/// form. On Windows the stored form carries the password DPAPI-protected in <see cref="PdfOptions.PasswordProtected"/>
/// and leaves <c>Password</c> empty, so neither `presets.json` nor the queue file holds the secret in clear text.
/// Other platforms store the password as before. A protected value from another machine or user restores to an
/// empty password instead of garbage.
/// </summary>
public static class PresetPasswordStorage
{
    /// <summary>A copy of the preset in stored form.</summary>
    public static Preset ForStorage(Preset preset)
    {
        if (!OperatingSystem.IsWindows() || preset.Pdf.Password.Length == 0)
            return preset;
        var copy = preset.Clone();
        try
        {
            var bytes = ProtectedData.Protect(Encoding.UTF8.GetBytes(copy.Pdf.Password), null, DataProtectionScope.CurrentUser);
            copy.Pdf.PasswordProtected = Convert.ToBase64String(bytes);
            copy.Pdf.Password = "";
        }
        catch (Exception ex) when (ex is CryptographicException or PlatformNotSupportedException)
        {
            // Protection unavailable: keep the plaintext form rather than lose the preset's password.
            copy.Pdf.PasswordProtected = null;
        }
        return copy;
    }

    /// <summary>Restores the password of a preset read from storage, in place. Unreadable protection means no password.</summary>
    public static void Restore(Preset preset)
    {
        if (string.IsNullOrEmpty(preset.Pdf.PasswordProtected))
            return;
        var stored = preset.Pdf.PasswordProtected;
        preset.Pdf.PasswordProtected = null;
        if (!OperatingSystem.IsWindows())
            return;
        try
        {
            var bytes = ProtectedData.Unprotect(Convert.FromBase64String(stored), null, DataProtectionScope.CurrentUser);
            if (preset.Pdf.Password.Length == 0)
                preset.Pdf.Password = Encoding.UTF8.GetString(bytes);
        }
        catch (Exception ex) when (ex is CryptographicException or FormatException or PlatformNotSupportedException)
        {
            preset.Pdf.Password = "";
        }
    }
}
