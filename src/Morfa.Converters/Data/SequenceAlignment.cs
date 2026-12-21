// Biological sequence alignments in NEXUS (.nex/.nxs/.nexus), FASTA (.fasta/.fa/.fas/.fna/.faa) and PHYLIP
// (.phy/.phylip). Every format is read into an ordered list of (name, sequence) records with an optional datatype
// (DNA, RNA, protein or standard) and written from it.
// Files are never trusted: scanning is iterative, NEXUS comment nesting is bounded, and malformed input or
// unaligned sequences going to PHYLIP/NEXUS are refused instead of written broken.

using System.Text;

using Morfa.Domain.Conversion;

namespace Morfa.Converters.Data;

internal enum SequenceType
{
    Unknown,
    Dna,
    Rna,
    Protein,
    Standard,
}

internal sealed record SequenceRecord(string Name, string Sequence);

internal sealed class SequenceAlignment
{
    private const int MaxCommentDepth = 64;
    private const int FastaLineWidth = 60;
    private const int StrictPhylipNameWidth = 10;

    public SequenceAlignment(IReadOnlyList<SequenceRecord> sequences, SequenceType type = SequenceType.Unknown)
    {
        if (sequences.Count == 0)
            throw new InvalidDataException("The alignment has no sequences.");
        Sequences = sequences;
        Type = type;
    }

    /// <summary>Sequences in their original order.</summary>
    public IReadOnlyList<SequenceRecord> Sequences { get; }

    /// <summary>Declared sequence datatype (from NEXUS FORMAT), or <see cref="SequenceType.Unknown"/>.</summary>
    public SequenceType Type { get; }

    public static SequenceAlignment Read(string text, string format)
    {
        text = text.TrimStart('\uFEFF');
        return format switch
        {
            "nex" => ReadNexus(text),
            "fasta" => ReadFasta(text),
            "phy" => ReadPhylip(text),
            _ => throw new NotSupportedException($"{format} is not a sequence alignment format."),
        };
    }

    public static string Write(SequenceAlignment alignment, string format, bool wrapped = true)
    {
        // PHYLIP and NEXUS describe one alignment: a row that is longer or shorter than the others has no place there.
        if (format is "nex" or "phy" && alignment.Sequences.Select(s => s.Sequence.Length).Distinct().Count() > 1)
            throw new ConversionRefusedException("error.unsupported_source", "The sequences are not aligned (different lengths), so PHYLIP and NEXUS can't hold them. Use FASTA.");
        return format switch
        {
            "nex" => WriteNexus(alignment),
            "fasta" => WriteFasta(alignment, wrapped),
            "phy" => WritePhylip(alignment, wrapped),
            _ => throw new NotSupportedException($"Sequence alignment to {format} is not supported."),
        };
    }

    // ───────────────────────── FASTA ─────────────────────────

    private static SequenceAlignment ReadFasta(string text)
    {
        var records = new List<SequenceRecord>();
        string? name = null;
        var sequence = new StringBuilder();
        void Flush()
        {
            if (name is not null)
                records.Add(new(name, sequence.ToString()));
            sequence.Clear();
        }
        foreach (var raw in text.Split('\n'))
        {
            var line = raw.Trim();
            if (line.StartsWith('>'))
            {
                Flush();
                var header = line[1..].Trim();
                name = header.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? $"sequence{records.Count + 1}";
            }
            else if (line.Length > 0 && !line.StartsWith(';'))
            {
                sequence.Append(line.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray());
            }
        }
        Flush();
        return new SequenceAlignment(records);
    }

    private static string WriteFasta(SequenceAlignment alignment, bool wrapped)
    {
        var text = new StringBuilder();
        foreach (var (name, sequence) in alignment.Sequences)
        {
            text.Append('>').Append(name).Append('\n');
            for (var at = 0; at < sequence.Length; at += wrapped ? FastaLineWidth : sequence.Length)
                text.Append(sequence.AsSpan(at, Math.Min(wrapped ? FastaLineWidth : sequence.Length, sequence.Length - at))).Append('\n');
        }
        return text.ToString();
    }

    // ───────────────────────── PHYLIP ─────────────────────────

    private static SequenceAlignment ReadPhylip(string text)
    {
        var lines = text.Replace("\r\n", "\n").Split('\n').Select(l => l.TrimEnd()).Where(l => l.Trim().Length > 0).ToList();
        if (lines.Count == 0)
            throw new InvalidDataException("The PHYLIP file is empty.");
        var header = lines[0].Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries);
        if (header.Length < 2 || !int.TryParse(header[0], out var count) || !int.TryParse(header[1], out var length)
            || count <= 0 || count > 100_000 || length <= 0)
            throw new InvalidDataException("The PHYLIP header must be a sequence count and a length.");

        var records = new List<(string Name, StringBuilder Sequence)>();
        var body = lines.Skip(1).ToList();
        if (body.Count < count)
            throw new InvalidDataException("The PHYLIP file has fewer sequences than its header says.");
        for (var i = 0; i < count; i++)
        {
            var line = body[i];
            // Strict PHYLIP: the name is exactly ten columns. Relaxed: the name ends at the first space.
            var name = line.Length > StrictPhylipNameWidth && line[..StrictPhylipNameWidth].Trim() is { Length: > 0 } strict
                && (line.Length == StrictPhylipNameWidth || line[StrictPhylipNameWidth] is ' ' || char.IsLetterOrDigit(line[StrictPhylipNameWidth]))
                ? strict
                : line.Split([' ', '\t'], StringSplitOptions.RemoveEmptyEntries).FirstOrDefault() ?? $"sequence{i + 1}";
            var sequence = new StringBuilder(Keep(line[name.Length..]));
            records.Add((name, sequence));
        }
        // Interleaved files continue every sequence in order, in blocks without names.
        for (var i = count; i < body.Count; i++)
            records[(i - count) % count].Sequence.Append(Keep(body[i]));
        var result = records.Select(r => r.Sequence.Length >= length
                ? new SequenceRecord(r.Name, r.Sequence.ToString()[..length])
                : throw new InvalidDataException($"Sequence {r.Name} is shorter than the header says."))
            .ToList();
        return new SequenceAlignment(result);

        static string Keep(string text) =>
            new([.. text.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray()]);
    }

    private static string WritePhylip(SequenceAlignment alignment, bool wrapped)
    {
        var length = alignment.Sequences[0].Sequence.Length;
        var text = new StringBuilder($"{alignment.Sequences.Count} {length}\n");
        foreach (var (name, sequence) in alignment.Sequences)
        {
            var shortName = name.Length > StrictPhylipNameWidth ? name[..StrictPhylipNameWidth] : name.PadRight(StrictPhylipNameWidth);
            text.Append(shortName);
            if (!wrapped)
                text.Append(sequence).Append('\n');
            else
            {
                for (var at = 0; at < sequence.Length; at += FastaLineWidth)
                    text.Append(at == 0 ? "" : new string(' ', StrictPhylipNameWidth))
                        .Append(sequence.AsSpan(at, Math.Min(FastaLineWidth, sequence.Length - at))).Append('\n');
            }
        }
        return text.ToString();
    }

    // ───────────────────────── NEXUS ─────────────────────────

    private static SequenceAlignment ReadNexus(string text)
    {
        var at = 0;
        SkipSpaces(text, ref at);
        if (!text.AsSpan(at).StartsWith("#NEXUS", StringComparison.OrdinalIgnoreCase))
            throw new InvalidDataException("Not a NEXUS file: the #NEXUS header is missing.");
        at += 6;

        var type = SequenceType.Unknown;
        List<string>? names = null;
        List<StringBuilder>? sequences = null;
        while (NextToken(text, ref at) is { } token)
        {
            var upper = token.ToUpperInvariant();
            if (upper == "MATRIX")
            {
                names = [];
                sequences = [];
                var rest = text[at..];
                var end = rest.IndexOf(';');
                if (end < 0)
                    throw new InvalidDataException("The NEXUS MATRIX is not closed with ';'.");
                at += end + 1;
                // One line per sequence, then continuation lines (interleaved files) without a name.
                var next = 0;
                foreach (var rawLine in rest[..end].Split('\n'))
                {
                    var line = rawLine.Trim();
                    if (line.Length == 0)
                        continue;
                    string name;
                    string tail;
                    if (line[0] is '\'' or '"')
                    {
                        var quote = line[0];
                        var close = line.IndexOf(quote, 1);
                        name = close < 0 ? line[1..] : line[1..close];
                        tail = close < 0 ? "" : line[(close + 1)..];
                    }
                    else
                    {
                        var space = line.IndexOfAny([' ', '\t']);
                        if (space <= 0)
                        {
                            // A continuation row (interleaved files): the records take turns.
                            if (sequences.Count > 0)
                                sequences[next++ % sequences.Count].Append(Clean(line));
                            continue;
                        }
                        name = line[..space];
                        tail = line[(space + 1)..];
                    }
                    names.Add(name);
                    sequences.Add(new StringBuilder(Clean(tail)));
                    next = 0;
                }
                continue;
            }
            if (upper.StartsWith("DATATYPE", StringComparison.Ordinal))
            {
                var value = upper.Contains('=') ? upper[(upper.IndexOf('=') + 1)..] : null;
                if (value is null && NextToken(text, ref at) is { } equals && equals == "=")
                    value = NextToken(text, ref at)?.ToUpperInvariant();
                type = value switch
                {
                    "DNA" => SequenceType.Dna,
                    "RNA" => SequenceType.Rna,
                    "PROTEIN" => SequenceType.Protein,
                    "STANDARD" => SequenceType.Standard,
                    _ => type,
                };
            }
        }
        if (names is null || sequences is null || names.Count == 0)
            throw new InvalidDataException("The NEXUS file has no MATRIX.");
        return new SequenceAlignment(names.Select((name, i) => new SequenceRecord(name, sequences[i].ToString())).ToList(), type);
    }

    private static string Clean(string text) =>
        new([.. text.Where(c => !char.IsWhiteSpace(c)).Select(char.ToUpperInvariant).ToArray()]);

    private static string WriteNexus(SequenceAlignment alignment)
    {
        var length = alignment.Sequences[0].Sequence.Length;
        var datatype = alignment.Type switch
        {
            SequenceType.Dna => "DNA",
            SequenceType.Rna => "RNA",
            SequenceType.Protein => "PROTEIN",
            SequenceType.Standard => "STANDARD",
            _ => "DNA",
        };
        var text = new StringBuilder("#NEXUS\n\nBEGIN DATA;\n");
        text.Append($"  DIMENSIONS NTAX={alignment.Sequences.Count} NCHAR={length};\n");
        text.Append($"  FORMAT DATATYPE={datatype} MISSING=? GAP=-;\n  MATRIX\n");
        foreach (var (name, sequence) in alignment.Sequences)
            text.Append("  ").Append(name.Replace(' ', '_')).Append(' ').Append(sequence).Append('\n');
        text.Append("  ;\nEND;\n");
        return text.ToString();
    }

    // ───────────────────────── Tokens ─────────────────────────

    /// <summary>Skips spaces and nested [comments], bounded in depth.</summary>
    private static void SkipSpaces(string text, ref int at)
    {
        while (at < text.Length)
        {
            if (char.IsWhiteSpace(text[at]))
                at++;
            else if (text[at] == '[')
            {
                var depth = 0;
                while (at < text.Length)
                {
                    if (text[at] == '[')
                    {
                        depth++;
                        if (depth > MaxCommentDepth)
                            throw new InvalidDataException("The NEXUS comments nest too deeply.");
                    }
                    else if (text[at] == ']' && --depth == 0)
                    {
                        at++;
                        break;
                    }
                    at++;
                }
            }
            else
            {
                break;
            }
        }
    }

    /// <summary>The next word, ';' or quoted string; null at the end.</summary>
    private static string? NextToken(string text, ref int at)
    {
        SkipSpaces(text, ref at);
        if (at >= text.Length)
            return null;
        if (text[at] is ';' or '=')
            return text[at++].ToString();
        if (text[at] is '\'' or '"')
        {
            var quote = text[at++];
            var end = text.IndexOf(quote, at);
            if (end < 0)
                end = text.Length - 1;
            var value = text[at..end];
            at = Math.Min(text.Length, end + 1);
            return value;
        }
        var start = at;
        while (at < text.Length && !char.IsWhiteSpace(text[at]) && text[at] is not (';' or '=' or '['))
            at++;
        return text[start..at];
    }
}
