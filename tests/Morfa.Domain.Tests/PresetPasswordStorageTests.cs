// At-rest PDF password protection: DPAPI on Windows, plaintext fallback elsewhere.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;
using Morfa.Domain.Queue;
using Morfa.Domain.Settings;

namespace Morfa.Domain.Tests;

public class PresetPasswordStorageTests
{
    private static Preset WithPassword(string password) => new()
    {
        Id = "pw",
        TargetFormat = "pdf",
        Pdf = new PdfOptions { Password = password },
    };

    [Fact]
    public void Stored_form_hides_the_password_on_windows_and_restore_brings_it_back()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows only");
        var stored = PresetPasswordStorage.ForStorage(WithPassword("s3cr3t"));

        Assert.Equal("", stored.Pdf.Password);
        Assert.False(string.IsNullOrEmpty(stored.Pdf.PasswordProtected));

        PresetPasswordStorage.Restore(stored);
        Assert.Equal("s3cr3t", stored.Pdf.Password);
        Assert.Null(stored.Pdf.PasswordProtected);
    }

    [Fact]
    public void An_unreadable_protected_value_restores_to_no_password()
    {
        var preset = WithPassword("");
        preset.Pdf.PasswordProtected = "not-valid-base64!!";

        PresetPasswordStorage.Restore(preset);

        Assert.Equal("", preset.Pdf.Password);
        Assert.Null(preset.Pdf.PasswordProtected);
    }

    [Fact]
    public void Saved_presets_file_never_contains_the_plaintext_on_windows()
    {
        Assert.SkipUnless(OperatingSystem.IsWindows(), "DPAPI is Windows only");
        using var dir = new TempDir();
        var store = new UserDataStore(dir.Path);
        store.Load();
        var preset = WithPassword("s3cr3t");
        store.Presets.RemoveAll(p => p.Id == "pw");
        store.Presets.Add(preset);
        store.SaveLibrary();

        var text = File.ReadAllText(Path.Combine(dir.Path, "presets.json"));
        Assert.DoesNotContain("s3cr3t", text);
        Assert.Contains("passwordProtected", text);

        var reloaded = new UserDataStore(dir.Path);
        reloaded.Load();
        Assert.Equal("s3cr3t", reloaded.Presets.First(p => p.Id == "pw").Pdf.Password);
    }

    [Fact]
    public void Queue_snapshot_hides_and_restores_the_password()
    {
        using var dir = new TempDir();
        var job = new ConversionJob([dir.File("a.docx")], WithPassword("s3cr3t"), "PDF");
        var snapshot = JobSnapshot.From(job);

        if (OperatingSystem.IsWindows())
            Assert.DoesNotContain("s3cr3t", snapshot.Preset);
        if (OperatingSystem.IsWindows())
            Assert.Equal("s3cr3t", snapshot.ToJob().Preset.Pdf.Password);
        else
            Assert.Contains("s3cr3t", snapshot.Preset);
    }
}
