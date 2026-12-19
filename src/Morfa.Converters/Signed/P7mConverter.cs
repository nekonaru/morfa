// Signed files (.p7m): a CMS / PKCS #7 SignedData envelope (RFC 5652; CAdES, as Italian e-invoices and signed PDFs
// are made) with the signed file inside. The content is taken out with .NET's SignedCms:
// System.Security.Cryptography.Pkcs, DER or BER, or the same as Base64 or PEM text, as some signing tools and mail
// programs save it. An envelope signed again is opened again, up to MaxDepth.
//
// The signature is NOT checked, and nothing in it is trusted: no certificate chain is built, no revocation list or
// time-stamp server is asked, nothing goes over the network. Only the content is extracted, so the result is the plain
// file without the proof the signature gives (the .p7m stays as it was, for that).
//
// The file inside is named after the envelope (invoice.xml.p7m -> invoice.xml) and its format comes from that name,
// else from its first bytes. JobQueue asks for that format (IEnvelopeOpener) and plans on from it, so
// P7M -> PDF -> JPG is one conversion.

using System.Security.Cryptography;
using System.Security.Cryptography.Pkcs;
using System.Text;
using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;
using Morfa.Domain.Formats;

namespace Morfa.Converters.Signed;

public sealed class P7mConverter : IConverter, IEnvelopeOpener
{
    /// <summary>The largest envelope opened: it is read whole, and the file inside is a second copy in memory.</summary>
    internal const long MaxSize = 512L * 1024 * 1024;

    /// <summary>Envelopes inside envelopes opened at most (each signature of a file signed again adds one).</summary>
    internal const int MaxDepth = 8;

    public string Id => "p7m";
    public string DisplayName => "Signed files (P7M)";
    public int MaxParallelism => 0;

    /// <summary>The file inside can be of any format Morfa reads: which one is known only from the file.</summary>
    public IReadOnlyList<ConversionEdge> Edges { get; } =
        [.. FormatRegistry.Known.Where(f => f.Id != "p7m").Select(f => new ConversionEdge("p7m", f.Id))];

    public EngineStatus GetStatus() => EngineStatus.Available("P7M → the signed file inside",
        $"{EngineVersions.BuiltIn} · {EngineVersions.Library("System.Security.Cryptography.Pkcs", typeof(SignedCms))}");

    public bool Opens(string format) => format == "p7m";

    public string InnerFormat(string path, string format) =>
        ContentSniff.FormatOf(InnerName(path), Open(path)) ?? throw new ConversionRefusedException("error.p7m_unknown_content");

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var content = Open(step.InputPath);
            var name = InnerName(step.OriginalSourcePath ?? step.InputPath);
            if (ContentSniff.FormatOf(name, content) != step.To)
                throw new ConversionRefusedException("error.p7m_unknown_content");
            progress?.Report(0.5);
            cancellationToken.ThrowIfCancellationRequested();
            // The file's own spelling of its extension (".jpeg") when it has one of the format's.
            var extension = FormatRegistry.ExtensionOf(name);
            if (FormatRegistry.FindByExtension(extension)?.Id != step.To)
                extension = FormatRegistry.Get(step.To).PrimaryExtension;
            if (step.Output.Allocate(extension) is not { } output)
                return [];
            File.WriteAllBytes(output, content);
            progress?.Report(1);
            return [output];
        }, cancellationToken);

    /// <summary>The name of the file inside: the envelope's without ".p7m" (each of them, for one signed again).</summary>
    internal static string InnerName(string path)
    {
        var name = Path.GetFileName(path);
        while (name.EndsWith(".p7m", StringComparison.OrdinalIgnoreCase))
            name = name[..^4];
        return name.Length > 0 ? name : "signed";
    }

    /// <summary>The content of the innermost signature; every layer is decoded in memory.</summary>
    internal static byte[] Open(string path)
    {
        var info = new FileInfo(path);
        if (!info.Exists)
            throw new FileNotFoundException("The signed file is gone.", path);
        if (info.Length > MaxSize)
            throw new InvalidDataException("The signed file is too large.");
        var bytes = File.ReadAllBytes(path);
        if (Content(bytes) is not { } first)
            throw new InvalidDataException("This is not a signed file: it holds no CMS signed data.");
        bytes = first;
        for (var depth = 1; depth < MaxDepth; depth++)
        {
            if (Content(bytes) is not { } inner)
                return bytes;
            bytes = inner;
        }
        throw new InvalidDataException("The signed file nests too deeply.");
    }

    /// <summary>The signed content of a CMS envelope, or null when the bytes are not one.</summary>
    private static byte[]? Content(byte[] bytes)
    {
        try
        {
            if (Der(bytes) is not { } der)
                return null;
            var cms = new SignedCms();
            cms.Decode(der);
            return cms.ContentInfo.Content is { Length: > 0 } content ? content : null;
        }
        catch (CryptographicException)
        {
            return null;
        }
    }

    /// <summary>The DER bytes: the file itself, or Base64 / PEM text around them.</summary>
    private static byte[]? Der(byte[] bytes)
    {
        if (bytes.Length >= 2 && bytes[0] == 0x30)
            return bytes;
        var text = Encoding.ASCII.GetString(bytes);
        if (text.Contains("-----BEGIN", StringComparison.Ordinal))
        {
            var lines = text.Replace("\r\n", "\n").Split('\n')
                .Where(line => !line.Contains("-----", StringComparison.Ordinal))
                .Select(line => line.Trim());
            text = string.Concat(lines);
        }
        text = string.Concat(text.Where(c => !char.IsWhiteSpace(c)));
        if (text.Length == 0 || !text.All(c => char.IsAsciiLetterOrDigit(c) || c is '+' or '/' or '='))
            return null;
        try
        {
            return Convert.FromBase64String(text);
        }
        catch (FormatException)
        {
            return null;
        }
    }
}
