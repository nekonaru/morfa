// The "morfa" commands: convert, watch, formats, presets. Writes results for people (one line per file) or, with
// --json, one JSON document for other programs. Exit codes: 0 everything converted, 1 some files failed,
// 2 wrong arguments or a missing input, 3 nothing to convert.

using System.Net.Http;
using System.Text.Json;
using Morfa.Converters.Infrastructure;
using Morfa.Domain.Conversion;
using Morfa.Domain.Formats;
using Morfa.Domain.Localization;
using Morfa.Domain.Platform;
using Morfa.Domain.Presets;
using Morfa.Domain.Settings;
using Morfa.Domain.Watching;
using Morfa.Domain.Workflows;
using Morfa.Platforms.Linux;
using Morfa.Platforms.Windows;

namespace Morfa.CommandLine;

internal static class Cli
{
    public const int Success = 0;
    public const int SomeFailed = 1;
    public const int UsageError = 2;
    public const int NothingToDo = 3;

    /// <param name="createHost">Engines and settings (tests pass a host with a temporary settings folder).</param>
    public static async Task<int> RunAsync(IReadOnlyList<string> args, TextWriter output, TextWriter errors,
        CancellationToken cancellationToken, Func<CliHost>? createHost = null)
    {
        var options = CliOptions.Parse(args);
        if (options.Error is not null)
        {
            errors.WriteLine($"morfa: {options.Error}");
            errors.WriteLine("Run 'morfa help' for usage.");
            return UsageError;
        }
        switch (options.Command)
        {
            case "help":
                output.Write(Help.Text(options.Inputs.FirstOrDefault()));
                return Success;
            case "version":
                output.WriteLine($"morfa {Help.Version}");
                return Success;
            case "completions":
                output.Write(Completions.Script(options.Inputs[0].ToLowerInvariant()));
                return Success;
        }

        await using var host = (createHost ?? (() => CliHost.Create()))();
        return options.Command switch
        {
            "convert" => await ConvertAsync(options, host, output, errors, cancellationToken),
            "watch" => await WatchAsync(options, host, output, errors, cancellationToken),
            "formats" => ListFormats(options, host, output, errors),
            "queue" => Queue(options, host, output, errors),
            "doctor" => Doctor(options, host, output, errors),
            "engines" => Engines(options, host, output, errors),
            "config" => Config(options, host, output, errors),
            "run" => await RunRecipeAsync(options, host, output, errors, cancellationToken),
            "stats" => Stats(options, host, output),
            "batch" => await BatchAsync(options, host, output, errors, cancellationToken),
            _ => ListPresets(host, output),
        };
    }

    private static async Task<int> ConvertAsync(CliOptions options, CliHost host, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        if (ResolvePreset(options, host, errors) is not { } preset)
            return UsageError;
        if (options.Output is not null)
            UseFolder(preset, options.Output);

        var missing = new List<string>();
        var files = ExpandInputs(options.Inputs, options.Recursive, missing);
        foreach (var path in missing)
            errors.WriteLine($"morfa: not found: {path}");
        if (missing.Count > 0)
            return UsageError;
        if (files.Count == 0)
        {
            errors.WriteLine("morfa: no files to convert.");
            return NothingToDo;
        }
        if (options.DryRun)
            return DryRun(files, preset, options, host, output);

        var job = await RunJobAsync(files, preset, host, options.JsonEvents ? output : options.Json || options.Quiet ? null : output,
            cancellationToken, options.JsonEvents);
        var done = job.Files.Count(f => f.State == FileState.Done);
        var failed = job.Files.Count(f => f.State is FileState.Failed or FileState.Cancelled);
        if (options.JsonEvents)
            WriteEvent(output, "done", json =>
            {
                json.WriteNumber("converted", done);
                json.WriteNumber("failed", failed);
            });
        else if (options.Json)
            WriteJson(job, host.Texts, output);
        else if (!options.Quiet)
            output.WriteLine(failed == 0
                ? $"Converted {done} of {job.Files.Count} file(s)."
                : $"Converted {done} of {job.Files.Count} file(s), {failed} failed.");
        return failed == 0 ? Success : SomeFailed;
    }

    private static async Task<int> WatchAsync(CliOptions options, CliHost host, TextWriter output, TextWriter errors, CancellationToken cancellationToken)
    {
        if (ResolvePreset(options, host, errors) is not { } preset)
            return UsageError;
        var rule = new WatchRule
        {
            // Unlike saved app rules, a CLI rule is recreated on every launch. Keep its generated-result state
            // stable so an inbox writing into itself does not reprocess its outputs after restarting the command.
            Id = "cli",
            Folder = Path.GetFullPath(options.Inputs[0]),
            IncludeSubfolders = options.Recursive,
            OutputFolder = options.Output is null ? "" : Path.GetFullPath(options.Output),
            Originals = options.MoveOriginals ? AfterConversion.MoveToOriginals : AfterConversion.Keep,
        };
        UseFolder(preset, rule.ResolvedOutputFolder);
        preset.Output.KeepFoldersFrom = rule.Folder; // as the app's watch folders: subfolders stay subfolders

        var settle = options.SettleSeconds is { } seconds ? TimeSpan.FromSeconds(seconds) : (TimeSpan?)null;
        await using var watcher = new FolderWatcher(rule,
            async (files, token) => await RunJobAsync(files, preset, host, options.Quiet ? null : output, token),
            settleTime: settle);
        if (!watcher.Start())
        {
            errors.WriteLine($"morfa: {watcher.Error}");
            return UsageError;
        }
        if (!options.Quiet)
            output.WriteLine($"Watching {rule.Folder} → {host.Texts.DisplayName(preset)}, saving to {rule.ResolvedOutputFolder}. Press Ctrl+C to stop.");
        try
        {
            await Task.Delay(Timeout.Infinite, cancellationToken);
        }
        catch (OperationCanceledException)
        {
        }
        return Success;
    }

    /// <summary>Runs one job and prints each file's result as soon as it is final (when <paramref name="output"/> is given).</summary>
    private static async Task<ConversionJob> RunJobAsync(IReadOnlyList<string> files, Preset preset, CliHost host, TextWriter? output,
        CancellationToken cancellationToken, bool jsonEvents = false)
    {
        var job = new ConversionJob(files, preset, host.Texts.DisplayName(preset));
        var printed = new HashSet<FileResult>();
        void Print(object? sender, ConversionJob updated)
        {
            if (output is null || updated != job)
                return;
            lock (printed)
            {
                foreach (var file in job.Files.Where(f => f.State is not (FileState.Pending or FileState.Running) && printed.Add(f)))
                {
                    if (jsonEvents)
                        WriteEvent(output, "file", json =>
                        {
                            json.WriteString("source", file.SourcePath);
                            json.WriteString("state", file.State.ToString().ToLowerInvariant());
                            json.WriteStartArray("outputs");
                            foreach (var path in file.Outputs)
                                json.WriteStringValue(path);
                            json.WriteEndArray();
                        });
                    else
                        output.WriteLine(Describe(file, host.Texts));
                }
            }
        }

        host.Queue.JobUpdated += Print;
        try
        {
            using var _ = cancellationToken.Register(job.Cancel);
            await host.Queue.RunAsync(job);
        }
        finally
        {
            host.Queue.JobUpdated -= Print;
        }
        Print(null, job);
        return job;
    }

    private static string Describe(FileResult file, ILocalizer texts)
    {
        var source = Shorten(file.SourcePath);
        return file.State switch
        {
            FileState.Done => $"ok    {source} -> {string.Join(", ", file.Outputs.Select(Shorten))}"
                + (file.NoticeKey is null ? "" : $" ({Notice(file, texts)})")
                + (file.MissingFonts.Count == 0 ? "" : $" (missing fonts: {string.Join(", ", file.MissingFonts)})"),
            FileState.Skipped => $"skip  {source} (the output file already exists)",
            FileState.Cancelled => $"stop  {source} (cancelled)",
            _ => $"fail  {source}: {Error(file, texts)}",
        };
    }

    private static string Error(FileResult file, ILocalizer texts)
    {
        var message = file.ErrorKey is null ? "conversion failed" : texts[file.ErrorKey];
        return string.IsNullOrWhiteSpace(file.ErrorDetail) ? message : $"{message} ({file.ErrorDetail})";
    }

    private static string Notice(FileResult file, ILocalizer texts) => texts.Notice(file);

    /// <summary>Relative to the current folder when the file is inside it, else the full path.</summary>
    private static string Shorten(string path)
    {
        var relative = Path.GetRelativePath(Environment.CurrentDirectory, path);
        return relative.StartsWith("..", StringComparison.Ordinal) || Path.IsPathRooted(relative) ? path : relative;
    }

    private static void WriteJson(ConversionJob job, ILocalizer texts, TextWriter output)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            json.WriteStartObject();
            json.WriteString("preset", job.PresetDisplayName);
            json.WriteString("target", job.Preset.TargetFormat);
            json.WriteNumber("converted", job.Files.Count(f => f.State == FileState.Done));
            json.WriteNumber("skipped", job.Files.Count(f => f.State == FileState.Skipped));
            json.WriteNumber("failed", job.Files.Count(f => f.State is FileState.Failed or FileState.Cancelled));
            json.WriteStartArray("files");
            foreach (var file in job.Files)
            {
                json.WriteStartObject();
                json.WriteString("source", file.SourcePath);
                json.WriteString("state", file.State.ToString().ToLowerInvariant());
                json.WriteStartArray("outputs");
                foreach (var path in file.Outputs)
                    json.WriteStringValue(path);
                json.WriteEndArray();
                if (file.State is FileState.Failed or FileState.Cancelled)
                    json.WriteString("error", Error(file, texts));
                else if (file.NoticeKey is not null)
                    json.WriteString("notice", Notice(file, texts));
                if (file.MissingFonts.Count > 0)
                {
                    json.WriteStartArray("missingFonts");
                    foreach (var font in file.MissingFonts)
                        json.WriteStringValue(font);
                    json.WriteEndArray();
                }
                json.WriteEndObject();
            }
            json.WriteEndArray();
            json.WriteEndObject();
        }
        output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>The preset from --to or --preset, with --quality and --overwrite/--skip applied (a copy).</summary>
    private static Preset? ResolvePreset(CliOptions options, CliHost host, TextWriter errors)
    {
        Preset preset;
        if (options.To is not null)
        {
            if (FindFormat(options.To) is not { } format)
            {
                errors.WriteLine($"morfa: unknown format '{options.To}'. Run 'morfa formats' for the list.");
                return null;
            }
            if (!format.Writable)
            {
                errors.WriteLine($"morfa: Morfa reads {format.DisplayName} but can't write it.");
                return null;
            }
            preset = new Preset { TargetFormat = format.Id };
        }
        else
        {
            var wanted = options.Preset!;
            Preset? Find(IEnumerable<Preset> presets) =>
                presets.FirstOrDefault(p => string.Equals(p.Id, wanted, StringComparison.OrdinalIgnoreCase))
                ?? presets.FirstOrDefault(p => string.Equals(host.Texts.DisplayName(p), wanted, StringComparison.OrdinalIgnoreCase));
            // Conversions first: a group of the same name (say a "Rotate" group next to your own "Rotate" preset)
            // must not hide one. A group is only found to say what it holds.
            var found = Find(host.Store.Presets.Where(p => !p.IsGroup && !p.IsTool)) ?? Find(host.Store.Presets);
            if (found is null)
            {
                errors.WriteLine($"morfa: no preset '{wanted}'. Run 'morfa presets' for the list.");
                return null;
            }
            if (found.IsGroup)
            {
                // A donut group converts nothing; name what it holds so the right one is easy to pick.
                var members = found.SubPresetIds.Select(host.Store.FindConversion).OfType<Preset>().Select(p => p.Id).ToList();
                errors.WriteLine(members.Count > 0
                    ? $"morfa: '{wanted}' is a group on the donut, not a conversion. Use one of: {string.Join(", ", members)}"
                    : $"morfa: '{wanted}' is a group on the donut, not a conversion, and has no presets left. Run 'morfa presets' for the list.");
                return null;
            }
            if (found.IsTool)
            {
                errors.WriteLine($"morfa: '{wanted}' is an interactive tool, not a conversion.");
                return null;
            }
            preset = found.Clone();
        }
        preset = host.Store.Settings.WithDefaultOutput(preset);
        if (options.Quality is { } quality)
            preset.Image.Quality = quality;
        if (options.Conflict is { } conflict)
            preset.Output.Conflict = conflict;
        if (options.KeepDates)
            preset.Output.KeepDates = true;
        if (options.Zip)
            preset.Output.ZipResult = true;
        if (!string.IsNullOrWhiteSpace(options.Pages))
            preset.Pdf.PageRange = options.Pages.Trim();
        return preset;
    }

    private static void UseFolder(Preset preset, string folder)
    {
        preset.Output.Location = OutputLocation.CustomFolder;
        preset.Output.CustomFolder = Path.GetFullPath(folder);
    }

    /// <summary>A format by id ("jpg") or by extension ("jpeg", ".jpg").</summary>
    internal static FileFormat? FindFormat(string text)
    {
        var key = text.Trim().TrimStart('.').ToLowerInvariant();
        return FormatRegistry.FindById(key) ?? FormatRegistry.FindByExtension(key);
    }

    /// <summary>
    /// Files from the arguments: files as given, wildcards ("*.heic", which cmd.exe and PowerShell pass on unexpanded)
    /// and folders (their files in formats Morfa knows; with --recursive also in sub folders).
    /// </summary>
    internal static List<string> ExpandInputs(IEnumerable<string> inputs, bool recursive, List<string> missing)
    {
        var option = recursive ? SearchOption.AllDirectories : SearchOption.TopDirectoryOnly;
        var files = new List<string>();
        foreach (var input in inputs)
        {
            if (input.IndexOfAny(['*', '?']) >= 0)
            {
                var folder = Path.GetDirectoryName(input) is { Length: > 0 } dir ? dir : ".";
                var matches = Directory.Exists(folder)
                    ? Directory.EnumerateFiles(folder, Path.GetFileName(input), option).ToList()
                    : [];
                if (matches.Count == 0)
                    missing.Add(input);
                files.AddRange(matches);
            }
            else if (Directory.Exists(input))
                files.AddRange(Directory.EnumerateFiles(input, "*", option).Where(f => FormatRegistry.Detect(f) is not null));
            else if (File.Exists(input))
                files.Add(input);
            else
                missing.Add(input);
        }
        return files.Select(Path.GetFullPath).Distinct(FileSystemPaths.Comparer).ToList();
    }

    /// <summary>
    /// Shows the route and the output path without creating anything. A bad route is reported but is not a conversion
    /// failure, so the exit code stays 0: the point is to let the user see what would happen.
    /// </summary>
    private static int DryRun(IReadOnlyList<string> files, Preset preset, CliOptions options, CliHost host, TextWriter output)
    {
        var planner = host.Catalog.CreatePlanner();
        var target = preset.TargetFormat.ToLowerInvariant();
        foreach (var path in files)
        {
            var from = FormatRegistry.Detect(path)?.Id.ToLowerInvariant()
                ?? Path.GetExtension(path).TrimStart('.').ToLowerInvariant();
            var route = planner.Plan(from, target);
            var steps = route?.Steps.Select(s => $"{s.From}->{s.To} by {s.Converter.DisplayName}").ToList() ?? [];
            var tokens = new OutputPathResolver.Tokens(path, host.Texts.DisplayName(preset), 0, DateTime.Now);
            var destination = OutputPathResolver.Resolve(preset.Output, tokens, target, p => File.Exists(p));
            if (options.JsonEvents)
            {
                WriteEvent(output, "plan", json =>
                {
                    json.WriteString("source", path);
                    json.WriteString("target", target);
                    json.WriteString("output", destination);
                    json.WriteBoolean("skipped", destination is null);
                    json.WriteBoolean("available", route is not null);
                    json.WriteStartArray("route");
                    foreach (var step in steps)
                        json.WriteStringValue(step);
                    json.WriteEndArray();
                });
            }
            else if (!options.Quiet)
            {
                output.WriteLine($"{Shorten(path)} -> {(destination is null ? "skipped (output exists)" : destination)}: {(route is null ? "no route" : string.Join(", ", steps))}");
            }
        }
        if (!options.JsonEvents && !options.Quiet)
            output.WriteLine($"Dry run: {files.Count} file(s), no output written.");
        return Success;
    }

    private static void WriteEvent(TextWriter output, string name, Action<Utf8JsonWriter> body)
    {
        using var stream = new MemoryStream();
        using (var json = new Utf8JsonWriter(stream))
        {
            json.WriteStartObject();
            json.WriteNumber("format", 2);
            json.WriteString("event", name);
            body(json);
            json.WriteEndObject();
        }
        output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
    }

    /// <summary>Runs a saved workflow. Validation errors are usage errors, conversion errors are runtime errors.</summary>
    private static async Task<int> RunRecipeAsync(CliOptions options, CliHost host, TextWriter output, TextWriter errors,
        CancellationToken cancellationToken)
    {
        var recipePath = options.Inputs[0];
        if (!File.Exists(recipePath))
        {
            errors.WriteLine($"morfa: recipe not found: {recipePath}");
            return UsageError;
        }
        RecipeFile recipe;
        IReadOnlyList<Preset> presets;
        try
        {
            using var stream = File.OpenRead(recipePath);
            recipe = JsonSerializer.Deserialize(stream, MorfaJsonContext.Default.RecipeFile)
                ?? throw new InvalidDataException("the recipe is empty");
            var validation = RecipeCompiler.Validate(recipe);
            if (!validation.IsValid)
            {
                errors.WriteLine($"morfa: {string.Join("; ", validation.Errors)}");
                return UsageError;
            }
            Preset? Find(string wanted) =>
                host.Store.Presets
                    .Where(p => !p.IsGroup && !p.IsTool)
                    .FirstOrDefault(p => string.Equals(p.Id, wanted, StringComparison.OrdinalIgnoreCase))
                ?? host.Store.Presets
                    .FirstOrDefault(p => string.Equals(host.Texts.DisplayName(p), wanted, StringComparison.OrdinalIgnoreCase));
            presets = RecipeCompiler.Compile(recipe, new Preset { TargetFormat = "png" }, Find);
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException
            or InvalidDataException or NullReferenceException)
        {
            errors.WriteLine($"morfa: {recipePath}: {ex.Message}");
            return UsageError;
        }

        var missing = new List<string>();
        var files = ExpandInputs(options.Inputs.Skip(1).ToList(), options.Recursive, missing);
        foreach (var path in missing)
            errors.WriteLine($"morfa: not found: {path}");
        if (missing.Count > 0)
            return UsageError;
        if (files.Count == 0)
        {
            errors.WriteLine("morfa: no files to convert.");
            return NothingToDo;
        }

        var folder = options.Output is null ? null : Path.GetFullPath(options.Output);
        RecipeRunResult result;
        try
        {
            result = await new RecipeRunner(host.Queue).RunAsync(recipe, files, presets, folder, cancellationToken);
        }
        catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException or UnauthorizedAccessException)
        {
            errors.WriteLine($"morfa: {ex.Message}");
            return SomeFailed;
        }

        if (options.Json)
        {
            using var stream = new MemoryStream();
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteNumber("format", 2);
                json.WriteString("recipe", recipe.Id);
                json.WriteNumber("converted", result.Outputs.Count);
                json.WriteNumber("failed", result.Failed);
                json.WriteStartArray("outputs");
                foreach (var path in result.Outputs)
                    json.WriteStringValue(path);
                json.WriteEndArray();
                json.WriteStartArray("errors");
                foreach (var error in result.Errors)
                    json.WriteStringValue(error);
                json.WriteEndArray();
                json.WriteEndObject();
            }
            output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
        }
        else if (!options.Quiet)
        {
            foreach (var error in result.Errors)
                errors.WriteLine($"morfa: {error}");
            foreach (var path in result.Outputs)
                output.WriteLine($"ok    {path}");
        }
        return result.Failed == 0 ? Success : SomeFailed;
    }

    /// <summary>Lists, verifies and pins optional engines. Pins are advisory in v2.</summary>
    private static int Engines(CliOptions options, CliHost host, TextWriter output, TextWriter errors)
    {
        var action = options.Inputs[0].ToLowerInvariant();
        if (action is "offline" or "online")
        {
            host.Store.Settings.Engine ??= new();
            host.Store.Settings.Engine.Offline = action == "offline";
            host.Store.SaveSettings();
            output.WriteLine($"Engine downloads are now {(host.Store.Settings.Engine.Offline ? "off" : "on")}.");
            return Success;
        }
        if (action == "pin")
        {
            var id = options.Inputs[1];
            if (EngineDownloads.Packages.All(p => p.Id != id))
            {
                errors.WriteLine($"morfa: unknown engine package '{id}'.");
                return UsageError;
            }
            var version = options.Inputs[2].Trim();
            if (version.Length == 0)
            {
                errors.WriteLine("morfa: pin needs a non-empty version.");
                return UsageError;
            }
            host.Store.Settings.Engine ??= new();
            host.Store.Settings.Engine.PinnedVersions ??= [];
            host.Store.Settings.Engine.PinnedVersions[id] = version;
            host.Store.SaveSettings();
            output.WriteLine($"{id} is pinned to {version} (advisory in v2).");
            return Success;
        }

        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
            var installer = new EngineInstaller(http);
            var failed = 0;
            foreach (var package in EngineDownloads.Packages)
            {
                var installed = installer.IsInstalled(package);
                var manifest = package.Components.Count > 0 && EngineDownloads.Components.TryGetValue(package.Components[0], out var first)
                    ? first.Version
                    : "-";
                string? pinned = null;
                host.Store.Settings.Engine?.PinnedVersions?.TryGetValue(package.Id, out pinned);
                if (action == "list")
                    output.WriteLine($"{package.Id,-14} {(installed ? "installed" : "not installed"),-13} manifest {manifest,-12} pin {pinned ?? "-"}");
                if (action != "verify")
                    continue;
                foreach (var componentId in package.Components)
                {
                    if (!EngineDownloads.Components.TryGetValue(componentId, out var component))
                    {
                        if (installed)
                        {
                            output.WriteLine($"mismatch {componentId}: unavailable on this platform");
                            failed++;
                        }
                        continue;
                    }
                    if (!installed)
                    {
                        output.WriteLine($"not installed {componentId} {component.Version}");
                        continue;
                    }
                    var result = installer.IsUpToDate(package) ? "ok" : "mismatch";
                    output.WriteLine($"{result,-8} {componentId} {component.Version}");
                    if (result == "mismatch")
                        failed++;
                }
                if (installed && !string.IsNullOrWhiteSpace(pinned) && pinned != manifest)
                {
                    output.WriteLine($"mismatch {package.Id}: pin {pinned} but manifest {manifest}");
                    failed++;
                }
            }
            if (action == "verify" && failed == 0)
                output.WriteLine("All installed engines match their checksums and pins.");
            return failed == 0 ? Success : SomeFailed;
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            errors.WriteLine($"morfa: {ex.Message}");
            return SomeFailed;
        }
    }

    /// <summary>Exports or imports the whole local configuration bundle.</summary>
    private static int Config(CliOptions options, CliHost host, TextWriter output, TextWriter errors)
    {
        var action = options.Inputs[0].ToLowerInvariant();
        var path = options.Inputs[1];
        try
        {
            if (action == "export")
            {
                host.Store.ExportConfig(path);
                output.WriteLine($"Configuration exported to {path}.");
            }
            else
            {
                host.Store.ImportConfig(path);
                output.WriteLine($"Configuration imported from {path}.");
            }
            return Success;
        }
        catch (Exception ex) when (ex is IOException or JsonException or InvalidDataException or UnauthorizedAccessException
            or ArgumentException or NotSupportedException)
        {
            errors.WriteLine($"morfa: {path}: {ex.Message}");
            return UsageError;
        }
    }

    /// <summary>History totals from the same data as the Home dashboard.</summary>
    private static int Stats(CliOptions options, CliHost host, TextWriter output)
    {
        var stats = Morfa.Domain.History.HistoryStats.Of(host.Store.History);
        if (options.Json)
        {
            using var stream = new MemoryStream();
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteNumber("format", 2);
                json.WriteNumber("total", stats.Total);
                json.WriteNumber("succeeded", stats.Succeeded);
                json.WriteNumber("failed", stats.Failed);
                json.WriteNumber("successRate", stats.SuccessRate);
                json.WriteNumber("bytesIn", stats.BytesIn);
                json.WriteNumber("bytesOut", stats.BytesOut);
                if (stats.TopFormat is not null) json.WriteString("topFormat", stats.TopFormat); else json.WriteNull("topFormat");
                if (stats.TopPreset is not null) json.WriteString("topPreset", stats.TopPreset); else json.WriteNull("topPreset");
                json.WriteNumber("thisWeek", stats.ThisWeek);
                json.WriteEndObject();
            }
            output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
            return Success;
        }
        if (!options.Quiet)
        {
            output.WriteLine($"Conversions: {stats.Total} ({stats.Succeeded} succeeded, {stats.Failed} failed, {stats.SuccessRate:P0} successful)");
            output.WriteLine($"Bytes: {stats.BytesIn} in, {stats.BytesOut} out");
            output.WriteLine($"Top format: {stats.TopFormat ?? "-"}; top preset: {stats.TopPreset ?? "-"}");
            output.WriteLine($"Last 7 days: {stats.ThisWeek}");
        }
        return Success;
    }

    private sealed class BatchJob
    {
        public required IReadOnlyList<string> Files { get; init; }
        public string? To { get; init; }
        public string? Preset { get; init; }
        public string? Output { get; init; }
    }

    private static bool TryGet(JsonElement obj, string name, out JsonElement value)
    {
        foreach (var property in obj.EnumerateObject())
        {
            if (string.Equals(property.Name, name, StringComparison.OrdinalIgnoreCase))
            {
                value = property.Value;
                return true;
            }
        }
        value = default;
        return false;
    }

    /// <summary>Reads an optional string property. False when present but not a non-empty string.</summary>
    private static bool TryGetOptionalString(JsonElement obj, string name, out string? value)
    {
        value = null;
        if (!TryGet(obj, name, out var element))
            return true;
        if (element.ValueKind != JsonValueKind.String || string.IsNullOrWhiteSpace(element.GetString()))
            return false;
        value = element.GetString();
        return true;
    }

    /// <summary>
    /// Runs every job of a format-1 manifest in order. A failed job does not stop later jobs; the exit code is 1
    /// when any file failed, 2 when the manifest itself is invalid.
    /// </summary>
    private static async Task<int> BatchAsync(CliOptions options, CliHost host, TextWriter output, TextWriter errors,
        CancellationToken cancellationToken)
    {
        var path = options.Inputs[0];
        List<BatchJob> jobs;
        try
        {
            using var document = JsonDocument.Parse(File.ReadAllText(path));
            var root = document.RootElement;
            if (root.ValueKind != JsonValueKind.Object
                || !TryGet(root, "format", out var formatEl) || formatEl.ValueKind != JsonValueKind.Number
                || formatEl.GetInt32() != 1)
            {
                errors.WriteLine($"morfa: {path}: unsupported manifest format; expected 1.");
                return UsageError;
            }
            if (!TryGet(root, "jobs", out var jobsEl) || jobsEl.ValueKind != JsonValueKind.Array || jobsEl.GetArrayLength() == 0)
            {
                errors.WriteLine($"morfa: {path}: the manifest has no jobs.");
                return UsageError;
            }
            jobs = [];
            var index = 0;
            foreach (var jobEl in jobsEl.EnumerateArray())
            {
                if (jobEl.ValueKind != JsonValueKind.Object
                    || !TryGet(jobEl, "files", out var filesEl) || filesEl.ValueKind != JsonValueKind.Array
                    || filesEl.GetArrayLength() == 0
                    || filesEl.EnumerateArray().Any(f => f.ValueKind != JsonValueKind.String
                        || string.IsNullOrWhiteSpace(f.GetString())))
                {
                    errors.WriteLine($"morfa: {path}: job {index + 1} has no valid files.");
                    return UsageError;
                }
                if (!TryGetOptionalString(jobEl, "to", out var to)
                    || !TryGetOptionalString(jobEl, "preset", out var presetName)
                    || !TryGetOptionalString(jobEl, "output", out var jobOutput))
                {
                    errors.WriteLine($"morfa: {path}: job {index + 1} has a malformed \"to\", \"preset\" or \"output\" value.");
                    return UsageError;
                }
                if ((to is null) == (presetName is null))
                {
                    errors.WriteLine($"morfa: {path}: job {index + 1} needs exactly one of \"to\" or \"preset\".");
                    return UsageError;
                }
                jobs.Add(new BatchJob
                {
                    Files = filesEl.EnumerateArray().Select(f => f.GetString()!).ToList(),
                    To = to,
                    Preset = presetName,
                    Output = jobOutput,
                });
                index++;
            }
        }
        catch (Exception ex) when (ex is JsonException or IOException or UnauthorizedAccessException or InvalidDataException
            or ArgumentException or NotSupportedException or InvalidOperationException or FormatException)
        {
            errors.WriteLine($"morfa: {path}: {ex.Message}");
            return UsageError;
        }

        var converted = 0;
        var failed = 0;
        var anyFailed = false;
        for (var i = 0; i < jobs.Count; i++)
        {
            if (cancellationToken.IsCancellationRequested)
            {
                anyFailed = true;
                break;
            }
            var job = jobs[i];
            try
            {
                var jobOptions = new CliOptions
                {
                    To = job.To,
                    Preset = job.Preset,
                    Recursive = options.Recursive,
                    Output = job.Output,
                };
                if (ResolvePreset(jobOptions, host, errors) is not { } preset)
                {
                    anyFailed = true;
                    failed += job.Files.Count;
                    continue;
                }
                if (job.Output is not null)
                    UseFolder(preset, job.Output);
                var missing = new List<string>();
                var files = ExpandInputs(job.Files, options.Recursive, missing);
                foreach (var item in missing)
                    errors.WriteLine($"morfa: job {i + 1}: not found: {item}");
                if (missing.Count > 0)
                {
                    anyFailed = true;
                    failed += missing.Count;
                }
                if (files.Count == 0)
                {
                    anyFailed = true;
                    if (missing.Count == 0)
                        failed += 1;
                    continue;
                }
                if (!options.Json && !options.Quiet)
                    output.WriteLine($"Job {i + 1}: {host.Texts.DisplayName(preset)}");
                if (options.DryRun)
                {
                    DryRun(files, preset, options, host, options.Json ? TextWriter.Null : output);
                    continue;
                }
                var result = await RunJobAsync(files, preset, host,
                    options.Json || options.Quiet ? null : output, cancellationToken);
                converted += result.Files.Count(f => f.State == FileState.Done);
                var jobFailed = result.Files.Count(f => f.State is FileState.Failed or FileState.Cancelled);
                failed += jobFailed;
                if (jobFailed > 0)
                    anyFailed = true;
            }
            catch (Exception ex) when (ex is IOException or InvalidDataException or InvalidOperationException
                or UnauthorizedAccessException or ArgumentException or NotSupportedException)
            {
                errors.WriteLine($"morfa: job {i + 1}: {ex.Message}");
                anyFailed = true;
                failed += job.Files.Count;
            }
        }

        if (options.Json)
        {
            using var stream = new MemoryStream();
            using (var json = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
            {
                json.WriteStartObject();
                json.WriteNumber("format", 2);
                json.WriteNumber("converted", converted);
                json.WriteNumber("failed", failed);
                json.WriteEndObject();
            }
            output.WriteLine(System.Text.Encoding.UTF8.GetString(stream.ToArray()));
        }
        else if (!options.Quiet && !options.DryRun)
        {
            output.WriteLine($"Converted {converted} file(s), {failed} failed.");
        }
        return anyFailed || failed > 0 ? SomeFailed : Success;
    }

    /// <summary>
    /// Local health check. Missing optional engines and missing permissions are warnings, because Morfa can run
    /// without them. Unreadable settings or a corrupt queue are errors and give a nonzero exit.
    /// </summary>
    private static int Doctor(CliOptions options, CliHost host, TextWriter output, TextWriter errors)
    {
        var failed = 0;
        void Ok(string name, string detail) => output.WriteLine($"ok      {name}: {detail}");
        void Warn(string name, string detail) => output.WriteLine($"warning {name}: {detail}");
        void Error(string name, string detail)
        {
            output.WriteLine($"error   {name}: {detail}");
            failed++;
        }

        var folder = host.Store.Directory;
        var settings = Path.Combine(folder, "settings.json");
        var settingsMissing = !File.Exists(settings);
        if (settingsMissing)
            Warn("settings", "no file yet; defaults are in use");
        else
        {
            try
            {
                using var json = JsonDocument.Parse(File.ReadAllText(settings));
                Ok("settings", $"schema {json.RootElement.GetProperty("schemaVersion").GetInt32()}");
            }
            catch (Exception ex) when (ex is JsonException or KeyNotFoundException or InvalidOperationException
                or IOException or UnauthorizedAccessException or FormatException)
            {
                Error("settings", $"{settings}: {ex.Message}");
            }
        }
        if (File.Exists(settings + ".broken"))
            Error("settings backup", $"{settings}.broken was kept for inspection; restore or remove it by hand");
        if (File.Exists(Path.Combine(folder, ".queue-v2.json.broken")))
            Error("queue backup", "a broken queue file was kept for inspection; restore or remove it by hand");
        Ok("queue", $"{host.QueueStore.Load().Jobs.Count} saved job(s)");

        try
        {
            using var http = new HttpClient(new SocketsHttpHandler { AllowAutoRedirect = false });
            var installer = new EngineInstaller(http);
            var installed = 0;
            var outdated = 0;
            foreach (var package in EngineDownloads.Packages)
            {
                if (!installer.IsInstalled(package))
                    continue;
                installed++;
                if (!installer.IsUpToDate(package))
                {
                    outdated++;
                    Warn("engine", $"{package.Id} is installed but not the pinned version");
                }
            }
            Ok("engines", $"{installed} installed, {outdated} not pinned (optional engines may be absent)");
        }
        catch (Exception ex) when (ex is IOException or UnauthorizedAccessException or InvalidDataException)
        {
            Warn("engines", ex.Message);
        }

        try
        {
            var root = Path.GetPathRoot(folder);
            if (root is not null && new DriveInfo(root).AvailableFreeSpace < 500L * 1024 * 1024)
                Warn("disk", "less than 500 MB free in the data folder");
            else
                Ok("disk", "enough free space in the data folder");
        }
        catch (Exception ex) when (ex is ArgumentException or IOException or UnauthorizedAccessException)
        {
            Warn("disk", ex.Message);
        }

        if (OperatingSystem.IsMacOS())
        {
            var granted = new Morfa.Platforms.MacOS.MacOSPlatformServices().HasAccessibilityPermission;
            if (granted) Ok("accessibility", "granted");
            else Warn("accessibility", "not granted; keyboard and drag gestures need it");
        }
        if (OperatingSystem.IsWindows())
        {
            var state = Elevation.Probe();
            if (state.ShellCannotReachMorfa)
                Warn("elevation", "Explorer cannot reach an elevated Morfa; window drops will not work");
            else
                Ok("elevation", state.ToString());
        }
        if (OperatingSystem.IsLinux())
        {
            var linux = new LinuxPlatformServices();
            if (LinuxPlatformServices.IsWaylandSession && !linux.SupportsGlobalPointerGestures)
                Warn("session", linux.GlobalPointerGesturesUnavailableReason ?? "Wayland gestures unavailable");
        }

        if (options.Fix)
        {
            if (settingsMissing)
            {
                host.Store.SaveSettings();
                Ok("repair", "created settings.json with defaults");
            }
            else
            {
                Ok("repair", "nothing to repair automatically; a broken file needs a human decision");
            }
        }

        if (failed > 0)
            errors.WriteLine($"morfa: {failed} check(s) failed.");
        return failed == 0 ? Success : SomeFailed;
    }

    /// <summary>
    /// Inspects or edits the v2 queue file. Changes take effect the next time Morfa starts; this command never runs
    /// conversions itself, so it is safe to call while the app is closed.
    /// </summary>
    private static int Queue(CliOptions options, CliHost host, TextWriter output, TextWriter errors)
    {
        var action = options.Inputs[0].ToLowerInvariant();
        if (action != "list" && !host.QueueStore.Enabled)
        {
            errors.WriteLine("morfa: queue persistence is turned off in settings; no change was made.");
            return UsageError;
        }
        if (action == "clear")
        {
            host.QueueStore.Clear();
            output.WriteLine("The queue is empty.");
            return Success;
        }
        var file = host.QueueStore.Load();
        if (action == "list")
        {
            if (file.Jobs.Count == 0)
                output.WriteLine("The queue is empty.");
            foreach (var job in file.Jobs)
            {
                var paused = job.Paused ? " (paused)" : "";
                output.WriteLine($"{job.Id}  {job.State}{paused}  {job.PresetDisplayName}  {job.Sources.Count} file(s)");
            }
            return Success;
        }
        var id = options.Inputs[1];
        var saved = file.Jobs.FirstOrDefault(j => j.Id == id);
        if (saved is null)
        {
            errors.WriteLine($"morfa: no queued job '{id}'.");
            return UsageError;
        }
        saved.Paused = action == "pause";
        host.QueueStore.Upsert(saved);
        output.WriteLine($"{saved.Id} is now {saved.State}{(saved.Paused ? " (paused)" : " (waiting)")}.");
        return Success;
    }

    private static int ListFormats(CliOptions options, CliHost host, TextWriter output, TextWriter errors)
    {
        if (options.Inputs.FirstOrDefault() is { } name)
        {
            if (FindFormat(name) is not { } from)
            {
                errors.WriteLine($"morfa: unknown format '{name}'.");
                return UsageError;
            }
            var installed = host.Catalog.CreatePlanner();
            // Engines a download would add, not those this platform lacks (JPEG XR is read with Windows' own codec).
            var everything = host.Catalog.CreatePlanner(host.Catalog.All
                .Where(c => host.Catalog.StatusOf(c).ReasonKey != "engine.reason.unsupported_platform")
                .Select(c => c.Id).ToList());
            var targets = FormatRegistry.Known.Where(t => t.Writable && t.Id != from.Id && t.Id != FormatRegistry.Folder).ToList();
            var now = targets.Where(t => installed.CanConvert(from.Id, t.Id)).Select(t => t.Id).ToList();
            var later = targets.Where(t => !now.Contains(t.Id) && everything.CanConvert(from.Id, t.Id)).Select(t => t.Id).ToList();
            output.WriteLine($"{from.DisplayName} ({string.Join(", ", from.Extensions)}) converts to:");
            output.WriteLine(now.Count > 0 ? "  " + string.Join(", ", now) : "  (nothing with the engines installed now)");
            if (later.Count > 0)
                output.WriteLine($"With optional engines (install them in Morfa, Settings → Engines):{Environment.NewLine}  {string.Join(", ", later)}");
            return Success;
        }

        foreach (var group in FormatRegistry.Known.Where(f => f.Id != FormatRegistry.Folder).GroupBy(f => f.Category))
        {
            output.WriteLine($"{group.Key}:");
            foreach (var format in group)
                output.WriteLine($"  {format.Id,-10} {format.DisplayName}{(format.Writable ? "" : " (read only)")}  .{string.Join(" .", format.Extensions)}");
        }
        output.WriteLine();
        output.WriteLine("Run 'morfa formats <format>' to see what a format converts to.");
        return Success;
    }

    private static int ListPresets(CliHost host, TextWriter output)
    {
        output.WriteLine($"{"ID",-24} {"NAME",-28} TARGET");
        foreach (var preset in host.Store.Presets.Where(p => !p.IsGroup && !p.IsTool))
            output.WriteLine($"{preset.Id,-24} {host.Texts.DisplayName(preset),-28} {preset.TargetFormat}");
        output.WriteLine();
        output.WriteLine("Use one with: morfa convert <files> --preset <id or name>");
        return Success;
    }
}
