// Signed envelopes: the file inside is taken out (and converted on), the signature is not checked.

using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Security.Cryptography.X509Certificates;
using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class P7mTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    /// <summary>A real CMS SignedData around <paramref name="inner"/>, from a throw-away self-signed certificate.</summary>
    private static byte[] Sign(byte[] inner)
    {
        using var key = RSA.Create(2048);
        var request = new CertificateRequest("CN=Morfa Test", key, HashAlgorithmName.SHA256, RSASignaturePadding.Pkcs1);
        using var certificate = request.CreateSelfSigned(DateTimeOffset.Now.AddDays(-1), DateTimeOffset.Now.AddDays(1));
        var cms = new SignedCms(new ContentInfo(inner), detached: false);
        cms.ComputeSignature(new CmsSigner(certificate) { IncludeOption = X509IncludeOption.EndCertOnly });
        return cms.Encode();
    }

    [Fact]
    public async Task A_signed_PDF_is_opened_and_converted_on()
    {
        var dir = fx.NewFolder();
        var tiff = EngineFixture.MakeMultiPageTiff(dir, 2);
        var pdf = (await fx.ConvertAsync([tiff], new Preset { TargetFormat = "pdf" })).Outputs.Single();
        var signed = Path.Combine(dir, "document.pdf.p7m");
        File.WriteAllBytes(signed, Sign(File.ReadAllBytes(pdf)));

        var job = await fx.ConvertAsync([signed], new Preset { TargetFormat = "png" });

        Assert.Equal(JobState.Completed, job.State);
        Assert.Equal(2, job.Outputs.Count()); // two pages of the PDF inside
    }

    [Fact]
    public async Task The_signed_file_comes_out_unchanged()
    {
        var dir = fx.NewFolder();
        var original = EngineFixture.MakeImage(dir, "photo.png", ImageMagick.MagickFormat.Png);
        var signed = Path.Combine(dir, "photo.png.p7m");
        File.WriteAllBytes(signed, Sign(File.ReadAllBytes(original)));

        var job = await fx.ConvertAsync([signed], new Preset { TargetFormat = "png" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        Assert.Equal(File.ReadAllBytes(original), File.ReadAllBytes(job.Outputs.Single()));
    }

    [Fact]
    public async Task A_generic_backup_is_converted_as_what_it_holds()
    {
        var dir = fx.NewFolder();
        var png = EngineFixture.MakeImage(dir, "picture.png", ImageMagick.MagickFormat.Png);
        var bak = Path.Combine(dir, "picture.bak");
        File.Copy(png, bak);

        var job = await fx.ConvertAsync([bak], new Preset { TargetFormat = "jpg" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        Assert.EndsWith(".jpg", job.Outputs.Single());
    }

    [Fact]
    public async Task A_Word_backup_is_read_as_its_document()
    {
        var dir = fx.NewFolder();
        var wbk = Path.Combine(dir, "letter.wbk");
        using (var zip = System.IO.Compression.ZipFile.Open(wbk, System.IO.Compression.ZipArchiveMode.Create))
        {
            zip.CreateEntry("word/document.xml");
            zip.CreateEntry("[Content_Types].xml");
        }

        var job = await fx.ConvertAsync([wbk], new Preset { TargetFormat = "docx" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        Assert.EndsWith(".docx", job.Outputs.Single());
    }

    [Fact]
    public async Task A_backup_of_nothing_known_is_refused()
    {
        var dir = fx.NewFolder();
        var bak = Path.Combine(dir, "mystery.bak");
        File.WriteAllBytes(bak, [0, 0, 0, 0, 0, 0]);

        var job = await fx.ConvertAsync([bak], new Preset { TargetFormat = "pdf" });

        Assert.Equal(JobState.Failed, job.State);
    }

    [Fact]
    public async Task A_file_that_is_not_signed_data_is_refused()
    {
        var dir = fx.NewFolder();
        var fake = Path.Combine(dir, "fake.pdf.p7m");
        File.WriteAllText(fake, "not a signature");

        var job = await fx.ConvertAsync([fake], new Preset { TargetFormat = "pdf" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
