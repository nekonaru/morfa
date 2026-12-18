// Generic backup copies (.bak): a copy of some file whose format is recognised from its first bytes (or its name).
// JobQueue asks for the format inside (IEnvelopeOpener) and plans on from it, so BACKUP.BAK → PDF → JPG is one
// conversion. Nothing is trusted: the content is only read as the format it looks like, never run.

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;
using Morfa.Domain.Formats;

namespace Morfa.Converters.Signed;

public sealed class BakConverter : IConverter, IEnvelopeOpener
{
    /// <summary>Largest backup opened: it is read whole.</summary>
    internal const long MaxSize = 2L * 1024 * 1024 * 1024;

    public string Id => "bak";
    public string DisplayName => "Backup copies (BAK)";
    public int MaxParallelism => 0;

    /// <summary>The file inside can be of any format Morfa reads: which one is known only from the file.</summary>
    public IReadOnlyList<ConversionEdge> Edges { get; } =
        [.. FormatRegistry.Known.Where(f => f.Id != "bak").Select(f => new ConversionEdge("bak", f.Id))];

    public EngineStatus GetStatus() => EngineStatus.Available("BAK → the file inside, by its first bytes", EngineVersions.BuiltIn);

    public bool Opens(string format) => format == "bak";

    public string InnerFormat(string path, string format)
    {
        var content = File.ReadAllBytes(path);
        return ContentSniff.FormatOf(Path.GetFileNameWithoutExtension(path), content)
            ?? throw new ConversionRefusedException("error.bak_unknown_content");
    }

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var info = new FileInfo(step.InputPath);
            if (info.Length > MaxSize)
                throw new InvalidDataException("The backup is too large.");
            var content = File.ReadAllBytes(step.InputPath);
            var name = Path.GetFileNameWithoutExtension(step.OriginalSourcePath ?? step.InputPath);
            if (ContentSniff.FormatOf(name, content) != step.To)
                throw new ConversionRefusedException("error.bak_unknown_content");
            progress?.Report(0.5);
            cancellationToken.ThrowIfCancellationRequested();
            var extension = FormatRegistry.ExtensionOf(name);
            if (FormatRegistry.FindByExtension(extension)?.Id != step.To)
                extension = FormatRegistry.Get(step.To).PrimaryExtension;
            if (step.Output.Allocate(extension) is not { } output)
                return [];
            File.WriteAllBytes(output, content);
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
