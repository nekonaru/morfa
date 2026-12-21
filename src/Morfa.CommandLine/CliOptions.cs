// Parses the "morfa" command line. Kept dependency-free: a handful of commands and options.

using Morfa.Domain.Presets;

namespace Morfa.CommandLine;

/// <summary>A parsed command line. <see cref="Error"/> is set when the arguments are wrong.</summary>
internal sealed record CliOptions
{
    public string Command { get; init; } = "help";
    public List<string> Inputs { get; } = [];
    public string? To { get; set; }
    public string? Preset { get; set; }
    public string? Output { get; set; }
    public bool Recursive { get; set; }
    public int? Quality { get; set; }
    public ConflictPolicy? Conflict { get; set; }
    public bool Json { get; set; }
    public bool Quiet { get; set; }
    public bool MoveOriginals { get; set; }
    public bool KeepDates { get; set; }
    public bool Fix { get; set; }
    public bool DryRun { get; set; }
    public bool JsonEvents { get; set; }

    /// <summary>Pages to convert, as the PDF tools read them ("1-3, odd"). Null keeps the preset's.</summary>
    public string? Pages { get; set; }

    public bool Zip { get; set; }
    public double? SettleSeconds { get; set; }
    public string? Error { get; set; }

    public static readonly string[] Commands = ["convert", "watch", "formats", "presets", "doctor", "queue", "run", "engines", "config", "stats", "batch", "completions", "help", "version"];

    public static CliOptions Parse(IReadOnlyList<string> args)
    {
        if (args.Count == 0)
            return new CliOptions { Command = "help" };
        var first = args[0].ToLowerInvariant();
        var command = first switch
        {
            "-h" or "--help" or "/?" => "help",
            "-v" or "--version" => "version",
            _ => first,
        };
        var options = new CliOptions { Command = command };
        if (!Commands.Contains(command))
        {
            options.Error = $"Unknown command '{args[0]}'.";
            return options;
        }

        for (var i = 1; i < args.Count; i++)
        {
            var arg = args[i];
            string? Value()
            {
                if (i + 1 < args.Count)
                    return args[++i];
                options.Error ??= $"{arg} needs a value.";
                return null;
            }

            switch (arg.ToLowerInvariant())
            {
                case "-t" or "--to":
                    options.To = Value();
                    break;
                case "-p" or "--preset":
                    options.Preset = Value();
                    break;
                case "-o" or "--output":
                    options.Output = Value();
                    break;
                case "-r" or "--recursive":
                    options.Recursive = true;
                    break;
                case "-q" or "--quality":
                    var quality = Value();
                    if (quality is not null)
                    {
                        if (int.TryParse(quality, out var q) && q is >= 1 and <= 100)
                            options.Quality = q;
                        else
                            options.Error ??= "--quality must be a number from 1 to 100.";
                    }
                    break;
                case "--overwrite":
                    options.Conflict = ConflictPolicy.Overwrite;
                    break;
                case "--skip":
                    options.Conflict = ConflictPolicy.Skip;
                    break;
                case "--json":
                    options.Json = true;
                    break;
                case "--quiet":
                    options.Quiet = true;
                    break;
                case "--move-originals":
                    options.MoveOriginals = true;
                    break;
                case "--keep-dates":
                    options.KeepDates = true;
                    break;
                case "--zip":
                    options.Zip = true;
                    break;
                case "--fix":
                    options.Fix = true;
                    break;
                case "--dry-run":
                    options.DryRun = true;
                    break;
                case "--json-events":
                    options.JsonEvents = true;
                    break;
                case "--pages":
                    options.Pages = Value();
                    break;
                case "--settle":
                    var settle = Value();
                    if (settle is not null)
                    {
                        if (double.TryParse(settle, System.Globalization.NumberStyles.Float, System.Globalization.CultureInfo.InvariantCulture, out var s) && s >= 0)
                            options.SettleSeconds = s;
                        else
                            options.Error ??= "--settle must be a number of seconds.";
                    }
                    break;
                case "-h" or "--help":
                    options.Inputs.Insert(0, options.Command);
                    return options with { Command = "help" };
                default:
                    if (arg.StartsWith("--", StringComparison.Ordinal) || (arg.StartsWith('-') && arg.Length == 2))
                        options.Error ??= $"Unknown option '{arg}'.";
                    else
                        options.Inputs.Add(arg);
                    break;
            }
        }

        options.Error ??= options.Command switch
        {
            "convert" when options.Inputs.Count == 0 => "Give at least one file or folder to convert.",
            "convert" or "watch" when options.To is null == (options.Preset is null) => "Use either --to <format> or --preset <preset>.",
            "watch" when options.Inputs.Count != 1 => "Give exactly one folder to watch.",
            "queue" when options.Inputs.Count == 0 => "Give a queue action: list, pause, resume or clear.",
            "queue" when options.Inputs.Count > 2 => "Give at most a queue action and a job id.",
            "queue" when options.Inputs[0].ToLowerInvariant() is not ("list" or "pause" or "resume" or "clear") =>
                $"Unknown queue action '{options.Inputs[0]}'.",
            "queue" when options.Inputs[0].ToLowerInvariant() is "pause" or "resume" && options.Inputs.Count != 2 =>
                $"{options.Inputs[0]} needs a job id.",
            "queue" when options.Inputs[0].ToLowerInvariant() is "list" or "clear" && options.Inputs.Count != 1 =>
                $"{options.Inputs[0]} takes no job id.",
            "doctor" when options.Inputs.Count > 0 => "doctor takes no arguments.",
            "run" when options.Inputs.Count < 2 => "Give a recipe file and at least one file to convert.",
            "run" when options.DryRun => "--dry-run works with 'convert' only.",
            "run" when options.JsonEvents => "--json-events works with 'convert' only.",
            "watch" when options.DryRun => "--dry-run works with 'convert' only.",
            "engines" when options.Inputs.Count == 0 => "Give an engines action: list, verify, pin, offline or online.",
            "engines" when options.Inputs[0].ToLowerInvariant() is not ("list" or "verify" or "pin" or "offline" or "online") =>
                $"Unknown engines action '{options.Inputs[0]}'.",
            "engines" when options.Inputs[0].ToLowerInvariant() == "pin" && options.Inputs.Count != 3 =>
                "pin needs a package id and a version.",
            "engines" when options.Inputs[0].ToLowerInvariant() is "list" or "verify" or "offline" or "online" && options.Inputs.Count != 1 =>
                $"{options.Inputs[0]} takes no arguments.",
            "config" when options.Inputs.Count != 2 => "Give config export or import and a file path.",
            "config" when options.Inputs[0].ToLowerInvariant() is not ("export" or "import") =>
                $"Unknown config action '{options.Inputs[0]}'.",
            "stats" when options.Inputs.Count > 0 => "stats takes no arguments.",
            "stats" when options.JsonEvents => "--json-events works with 'convert' only.",
            "stats" when options.DryRun => "--dry-run works with 'convert' only.",
            "batch" when options.Inputs.Count != 1 => "Give exactly one manifest file.",
            "batch" when options.JsonEvents => "--json-events works with 'convert' only.",
            "batch" when options.To is not null || options.Preset is not null || options.Output is not null
                || options.Quality is not null || options.Conflict is not null || options.KeepDates || options.Zip
                || options.MoveOriginals || options.Fix || options.SettleSeconds is not null =>
                "Batch jobs take their options from the manifest, not the command line.",
            "completions" when options.Inputs.Count != 1 => "Give a shell: powershell, bash or zsh.",
            "completions" when options.Inputs[0].ToLowerInvariant() is not ("powershell" or "bash" or "zsh") =>
                $"Unknown shell '{options.Inputs[0]}'.",
            _ => null,
        };
        return options;
    }
}
