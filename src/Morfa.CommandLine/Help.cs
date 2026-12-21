// Usage text of the "morfa" command.

using System.Reflection;

namespace Morfa.CommandLine;

internal static class Help
{
    public static string Version =>
        typeof(Help).Assembly.GetCustomAttribute<AssemblyInformationalVersionAttribute>()?.InformationalVersion.Split('+')[0] ?? "?";

    public static string Text(string? command) => command?.ToLowerInvariant() switch
    {
        "convert" => Convert,
        "watch" => Watch,
        "formats" => "Usage: morfa formats [<format>]\n\nLists every format, or what one format converts to.\n",
        "presets" => "Usage: morfa presets\n\nLists the presets saved in Morfa (built-in and your own).\n",
        "queue" => QueueText,
        "doctor" => DoctorText,
        "stats" => "Usage: morfa stats [--json]\n\nPrints history totals: conversions, success rate, bytes in and out, top format and preset, and the last seven days.\n",
        "batch" => BatchText,
        "completions" => "Usage: morfa completions <powershell|bash|zsh>\n\nPrints a shell completion script for the morfa command.\n",
        "engines" => EnginesText,
        "config" => ConfigText,
        "run" => RunText,
        _ => General,
    };

    private const string EnginesText = """
        Usage: morfa engines list | verify | pin <package> <version> | offline | online

        Shows optional engines, checks installed checksums, records an advisory version pin, or
        turns downloads off and on. Installed and system engines work in offline mode.

        """;

    private const string ConfigText = """
        Usage: morfa config export <file> | import <file>

        Exports or restores settings, presets and profiles as one JSON file. No file contents,
        history outputs or PDF passwords are included. A newer bundle format is refused.

        """;

    private const string BatchText = """
        Usage: morfa batch <manifest.json> [options]

        Runs every job of a format-1 manifest in order:
          { "format": 1, "jobs": [ { "files": ["a.png"], "to": "jpg" },
                                   { "files": ["b.docx"], "preset": "to-pdf", "output": "out" } ] }
        Each job gives exactly one of "to" or "preset". A failed job does not stop later jobs.
        Options: --dry-run, --json, --quiet, --recursive.

        """;

    private const string RunText = """
        Usage: morfa run <recipe.json> <files or folders...> [options]

        Runs the steps of a saved workflow in order and prints the final outputs. Accepts --output, --json and
        --quiet. --recursive expands folders; conversion options come from the recipe, not from the command line.

        """;

    private const string QueueText = """
        Usage: morfa queue list | pause <job id> | resume <job id> | clear

        Reads or edits the persistent job file. Paused jobs are not restored when Morfa starts;
        resume marks them as waiting for the next start. 'clear' removes all saved jobs.

        """;

    private const string DoctorText = """
        Usage: morfa doctor [--fix]

        Checks settings, engines, disk space and platform permissions. Prints one line per check
        and exits 0 when no error was found. --fix creates a default settings file when none exists;
        it never overwrites a broken file.

        """;

    private const string General = """
        Morfa: convert files offline from the command line.

        Usage:
          morfa convert <files or folders...> --to <format> [options]
          morfa convert <files or folders...> --preset <preset> [options]
          morfa watch <folder> --to <format> [options]
          morfa formats [<format>]
          morfa presets
          morfa queue list
          morfa run recipe.json photo.png
          morfa engines list
          morfa config export backup.json
          morfa stats
          morfa batch jobs.json
          morfa completions powershell
          morfa doctor
          morfa help [<command>]
          morfa version

        Examples:
          morfa convert photo.heic --to jpg
          morfa convert *.png --to webp --quality 80 -o converted
          morfa convert D:\Scans --recursive --preset to-pdf
          morfa watch D:\Inbox --to pdf --move-originals

        Presets and engines are the ones in the Morfa app. Exit codes: 0 all converted, 1 some failed,
        2 wrong arguments or a missing input, 3 nothing to convert.

        """;

    private const string Convert = """
        Usage: morfa convert <files or folders...> (--to <format> | --preset <preset>) [options]

        Files can be wildcards (*.heic). Folders convert the files in them that Morfa knows.

        Options:
          -t, --to <format>      Target format, e.g. jpg, png, pdf, docx, mp4 (see 'morfa formats')
          -p, --preset <preset>  A preset from the app, by id or name (see 'morfa presets')
          -o, --output <folder>  Save there instead of next to the sources
          -r, --recursive        Include sub folders
          -q, --quality <1-100>  Image quality for JPG, WebP, AVIF, …
              --overwrite        Replace existing output files (default: add a number)
              --skip             Leave existing output files alone
              --keep-dates       Give converted files the created and modified dates of the originals
              --zip              Save the result of each file as one ZIP (a Shapefile's files together)
              --pages <range>    Pages to convert: 1-3, 5, odd, even, reverse (PDF tools)
              --json             Print the result as JSON (for scripts and other programs)
              --json-events      Print NDJSON events: file results, then one done event
              --dry-run          Show the planned route and output path; write no files
              --quiet            Print nothing but errors

        """;

    private const string Watch = """
        Usage: morfa watch <folder> (--to <format> | --preset <preset>) [options]

        Converts files that land in the folder until Ctrl+C. Files are converted once they are complete (no
        longer growing or open in another program). Output goes to a "converted" folder inside it unless -o is given.

        Options:
          -t, --to <format>      Target format
          -p, --preset <preset>  A preset from the app, by id or name
          -o, --output <folder>  Where converted files go (default: <folder>\converted)
          -r, --recursive        Also watch sub folders (their files keep the sub folder in the output)
              --move-originals   Move converted sources to <folder>\originals; files already waiting are
                                 converted at start
              --settle <seconds> How long a file must stay unchanged (default 2)
              --keep-dates       Give converted files the created and modified dates of the originals
              --zip              Save the result of each file as one ZIP (a Shapefile's files together)
              --quiet            Print nothing but errors

        """;
}
