// MIDI to MusicXML sheet music (built in, no engine).

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Music;

public sealed class MidiConverter : IConverter
{
    public string Id => "midi";
    public string DisplayName => "MIDI (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } = [new("mid", "musicxml")];

    public EngineStatus GetStatus() => EngineStatus.Available("Standard MIDI files → MusicXML sheet music", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var song = MidiSong.Read(File.ReadAllBytes(step.InputPath));
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.5);
            var xml = MusicXml.Write(song);
            if (step.Output.Allocate("musicxml") is not { } output)
                return [];
            File.WriteAllText(output, xml, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
