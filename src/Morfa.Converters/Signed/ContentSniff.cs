// What a file inside an envelope is: from its name's extension first, else from its first bytes. Shared by the signed
// (.p7m) and generic backup (.bak) openers.

using System.Text;
using Morfa.Domain.Formats;

namespace Morfa.Converters.Signed;

internal static class ContentSniff
{
    /// <summary>The format id of a file called <paramref name="name"/> with <paramref name="content"/>, or null.</summary>
    public static string? FormatOf(string name, byte[] content)
    {
        if (FormatRegistry.FindByExtension(Path.GetExtension(name).TrimStart('.')) is { } byName)
            return byName.Id;
        return Sniff(content);
    }

    /// <summary>The format id from the file's first bytes (the formats an envelope usually wraps), or null.</summary>
    public static string? Sniff(byte[] content)
    {
        if (content is [0x25, 0x50, 0x44, 0x46, ..]) return "pdf";
        if (content is [0x50, 0x4B, 0x03, 0x04, ..]) return "zip";
        if (content is [0x89, 0x50, 0x4E, 0x47, ..]) return "png";
        if (content is [0xFF, 0xD8, 0xFF, ..]) return "jpg";
        if (content is [0x47, 0x49, 0x46, 0x38, ..]) return "gif";
        if (content is [0x7B, 0x5C, 0x72, 0x74, ..]) return "rtf";
        var start = Encoding.ASCII.GetString(content, 0, Math.Min(content.Length, 64)).TrimStart();
        if (start.StartsWith("<?xml", StringComparison.Ordinal) || start.StartsWith('<'))
            return "xml";
        if (start.StartsWith("From ", StringComparison.Ordinal) || start.StartsWith("Content-Type:", StringComparison.OrdinalIgnoreCase)
            || start.StartsWith("MIME-Version:", StringComparison.OrdinalIgnoreCase))
            return "eml";
        if (start.StartsWith("%!PS", StringComparison.Ordinal))
            return "ps";
        return IsText(content) ? "txt" : null;
    }

    private static bool IsText(byte[] content)
    {
        foreach (var b in content.AsSpan(0, Math.Min(content.Length, 4096)))
        {
            if (b == 0)
                return false;
        }
        return true;
    }
}
