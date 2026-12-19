// Sogou cell dictionaries to a word list, a Rime dictionary or JSON.

using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;

namespace Morfa.Converters.Data;

public sealed class SogouConverter : IConverter
{
    public string Id => "sogou";
    public string DisplayName => "Sogou dictionary (built-in)";
    public int MaxParallelism => 0;

    public IReadOnlyList<ConversionEdge> Edges { get; } =
        [new("scel", "txt"), new("scel", "yaml"), new("scel", "json")];

    public EngineStatus GetStatus() => EngineStatus.Available("Sogou cell dictionaries → word list, Rime dictionary, JSON", EngineVersions.BuiltIn);

    public Task<IReadOnlyList<string>> ConvertAsync(ConversionStep step, IProgress<double>? progress, CancellationToken cancellationToken) =>
        Task.Run<IReadOnlyList<string>>(() =>
        {
            var dictionary = SogouScel.Read(step.InputPath, cancellationToken);
            if (dictionary.Entries.Count == 0)
                throw new InvalidDataException("The dictionary has no words.");
            cancellationToken.ThrowIfCancellationRequested();
            progress?.Report(0.5);
            var output = step.Output.Allocate(step.To);
            if (output is null)
                return [];
            var text = step.To switch
            {
                "yaml" => SogouScel.Rime(dictionary.Entries, SogouScel.RimeName(output)),
                "json" => SogouScel.Json(dictionary.Entries),
                _ => SogouScel.WordList(dictionary.Entries),
            };
            File.WriteAllText(output, text, new System.Text.UTF8Encoding(false));
            progress?.Report(1);
            return [output];
        }, cancellationToken);
}
