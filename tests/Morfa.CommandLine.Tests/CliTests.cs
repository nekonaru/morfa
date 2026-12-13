// End-to-end tests of the "morfa" command: real engines, a temporary settings folder, files in a temporary folder.

using System.Text.Json;
using Morfa.Domain.Conversion;
using Morfa.Domain.History;
using Morfa.Domain.Presets;
using Morfa.Domain.Queue;
using Morfa.Domain.Settings;
using Morfa.Domain.Workflows;

namespace Morfa.CommandLine.Tests;

public sealed class CliTests : IDisposable
{
    private readonly string _folder = Directory.CreateTempSubdirectory("morfa-cli-").FullName;
    private readonly string _settings = Directory.CreateTempSubdirectory("morfa-cli-settings-").FullName;

    public void Dispose()
    {
        foreach (var dir in new[] { _folder, _settings })
            try { Directory.Delete(dir, true); } catch (IOException) { }
    }

    private string Png(string name)
    {
        var path = Path.Combine(_folder, name);
        using var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Orange, 40, 30);
        image.Write(path, ImageMagick.MagickFormat.Png);
        return path;
    }

    private async Task<(int Code, string Output, string Errors)> Run(params string[] args)
    {
        var output = new StringWriter();
        var errors = new StringWriter();
        var code = await Cli.RunAsync(args, output, errors, TestContext.Current.CancellationToken, () => CliHost.Create(_settings));
        return (code, output.ToString(), errors.ToString());
    }

    [Fact]
    public async Task Converts_files_and_wildcards_into_an_output_folder()
    {
        Png("a.png");
        Png("b.png");
        var outFolder = Path.Combine(_folder, "out");

        var (code, output, errors) = await Run("convert", Path.Combine(_folder, "*.png"), "--to", "jpg", "-o", outFolder, "--quality", "70");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.Contains("Converted 2 of 2", output);
        Assert.True(File.Exists(Path.Combine(outFolder, "a.jpg")));
        Assert.True(File.Exists(Path.Combine(outFolder, "b.jpg")));
    }

    [Fact]
    public async Task Zip_saves_the_result_of_each_file_as_one_zip()
    {
        var geojson = Path.Combine(_folder, "places.geojson");
        File.WriteAllText(geojson, """{"type":"Feature","properties":{"n":1},"geometry":{"type":"Point","coordinates":[1,2]}}""");

        var (code, _, _) = await Run("convert", geojson, "--to", "shp", "--zip");

        Assert.Equal(Cli.Success, code);
        using var zip = System.IO.Compression.ZipFile.OpenRead(Path.Combine(_folder, "places.zip"));
        Assert.Equal(["places.cpg", "places.dbf", "places.prj", "places.shp", "places.shx"], zip.Entries.Select(e => e.Name).Order().ToArray());
        Assert.False(File.Exists(Path.Combine(_folder, "places.shp")));
    }

    [Fact]
    public async Task Keep_dates_copies_the_dates_of_the_originals()
    {
        var source = Png("old.png");
        var modified = new DateTime(2018, 5, 4, 12, 0, 0, DateTimeKind.Utc);
        File.SetLastWriteTimeUtc(source, modified);

        var (code, _, _) = await Run("convert", source, "--to", "jpg", "--keep-dates");

        Assert.Equal(Cli.Success, code);
        Assert.Equal(modified, File.GetLastWriteTimeUtc(Path.Combine(_folder, "old.jpg")));
    }

    [Fact]
    public async Task Json_output_lists_every_file()
    {
        var source = Png("a.png");

        var (code, output, _) = await Run("convert", source, "--to", ".webp", "--json");

        Assert.Equal(Cli.Success, code);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(1, json.RootElement.GetProperty("converted").GetInt32());
        var file = json.RootElement.GetProperty("files")[0];
        Assert.Equal("done", file.GetProperty("state").GetString());
        Assert.EndsWith("a.webp", file.GetProperty("outputs")[0].GetString());
    }

    [Fact]
    public async Task Compress_pdf_says_when_a_pdf_cant_get_smaller()
    {
        var source = Path.Combine(_folder, "scan.pdf");
        using (var image = new ImageMagick.MagickImage("gradient:#C04020-#2060C0", 1800, 1800))
        {
            image.AddNoise(ImageMagick.NoiseType.Gaussian, 0.6);
            image.Density = new ImageMagick.Density(600);
            image.Write(source, ImageMagick.MagickFormat.Pdf);
        }

        var (code, output, errors) = await Run("convert", source, "--preset", "compress-pdf", "--json");
        Assert.Equal(Cli.Success, code);
        var compressed = Path.Combine(_folder, "scan_compressed.pdf");
        Assert.True(new FileInfo(compressed).Length < new FileInfo(source).Length / 2, errors);
        using (var json = JsonDocument.Parse(output))
            Assert.False(json.RootElement.GetProperty("files")[0].TryGetProperty("notice", out _));

        // Compressed already: written unchanged, with a note.
        (code, output, _) = await Run("convert", compressed, "--preset", "compress-pdf");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("scan_compressed_compressed.pdf (Couldn't make it smaller", output);
    }

    [Fact]
    public async Task A_folder_converts_the_files_morfa_knows()
    {
        Png("a.png");
        File.WriteAllText(Path.Combine(_folder, "notes.unknownformat"), "x");

        var (code, output, _) = await Run("convert", _folder, "--preset", BuiltInData.CreatePresets().First(p => p.TargetFormat == "jpg").Id);

        Assert.Equal(Cli.Success, code);
        Assert.Contains("Converted 1 of 1", output);
    }

    [Fact]
    public async Task A_file_that_cannot_be_converted_fails_with_exit_code_1()
    {
        var text = Path.Combine(_folder, "notes.txt");
        File.WriteAllText(text, "hello");

        var (code, output, _) = await Run("convert", text, "--to", "mp3");

        Assert.Equal(Cli.SomeFailed, code);
        Assert.Contains("fail", output);
    }

    [Fact]
    public async Task An_empty_file_says_it_is_empty()
    {
        var empty = Path.Combine(_folder, "new.docx");
        File.WriteAllBytes(empty, []);

        var (code, output, _) = await Run("convert", empty, "--to", "pdf");

        Assert.Equal(Cli.SomeFailed, code);
        Assert.Contains("new.docx: The file is empty (0 bytes).", output);
    }

    [Theory]
    [InlineData(new[] { "convert", "a.png" }, "--to")]
    [InlineData(new[] { "convert", "a.png", "--to", "jpg", "--preset", "x" }, "--to")]
    [InlineData(new[] { "convert", "a.png", "--to", "nosuchformat" }, "unknown format")]
    [InlineData(new[] { "convert", "a.png", "--preset", "nosuchpreset" }, "no preset")]
    [InlineData(new[] { "convert", "a.png", "--preset", "rotate" }, "rotate-left, rotate-right, rotate-180")]
    [InlineData(new[] { "convert", "--to", "jpg" }, "at least one file")]
    [InlineData(new[] { "convert", "a.png", "--to", "jpg", "--quality", "300" }, "--quality")]
    [InlineData(new[] { "frobnicate" }, "Unknown command")]
    public async Task Wrong_arguments_explain_themselves_with_exit_code_2(string[] args, string message)
    {
        Png("a.png");
        var withPaths = args.Select(a => a == "a.png" ? Path.Combine(_folder, a) : a).ToArray();

        var (code, _, errors) = await Run(withPaths);

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains(message, errors, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task A_missing_input_is_reported()
    {
        var (code, _, errors) = await Run("convert", Path.Combine(_folder, "missing.png"), "--to", "jpg");

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("not found", errors);
    }

    [Fact]
    public async Task Watch_needs_an_existing_folder()
    {
        var (code, _, errors) = await Run("watch", Path.Combine(_folder, "nope"), "--to", "jpg");

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("not found", errors, StringComparison.OrdinalIgnoreCase);
    }

    [Fact]
    public async Task Watch_converts_files_that_arrive_until_cancelled()
    {
        using var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken);
        var output = new StringWriter();
        var watching = Cli.RunAsync(["watch", _folder, "--to", "jpg", "--settle", "0.2"], TextWriter.Synchronized(output), TextWriter.Null,
            stop.Token, () => CliHost.Create(_settings));

        await Task.Delay(500, TestContext.Current.CancellationToken);
        Png("arrived.png");
        var converted = Path.Combine(_folder, "converted", "arrived.jpg");
        for (var i = 0; i < 100 && !File.Exists(converted); i++)
            await Task.Delay(100, TestContext.Current.CancellationToken);
        stop.Cancel();

        Assert.Equal(Cli.Success, await watching);
        Assert.True(File.Exists(converted), output.ToString());
    }

    [Fact]
    public async Task A_shared_watch_folder_does_not_reconvert_its_outputs_after_restarting_the_command()
    {
        var args = new[] { "watch", _folder, "--to", "jpg", "-o", _folder, "--move-originals", "--settle", "0.1" };
        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            var watching = Cli.RunAsync(args, TextWriter.Null, TextWriter.Null, stop.Token, () => CliHost.Create(_settings));
            var input = Path.Combine(_folder, "arrived.webp");
            using (var image = new ImageMagick.MagickImage(ImageMagick.MagickColors.Orange, 40, 30))
                image.Write(input, ImageMagick.MagickFormat.WebP);
            var output = Path.Combine(_folder, "arrived.jpg");
            for (var i = 0; i < 100 && !File.Exists(Path.Combine(_folder, "originals", "arrived.webp")); i++)
                await Task.Delay(100, TestContext.Current.CancellationToken);
            stop.Cancel();
            Assert.Equal(Cli.Success, await watching);
            Assert.True(File.Exists(output));
            Assert.True(File.Exists(Path.Combine(_folder, "originals", "arrived.webp")));
            using var decoded = new ImageMagick.MagickImage(output);
            Assert.Equal(ImageMagick.MagickFormat.Jpeg, decoded.Format);
        }

        using (var stop = CancellationTokenSource.CreateLinkedTokenSource(TestContext.Current.CancellationToken))
        {
            var watching = Cli.RunAsync(args, TextWriter.Null, TextWriter.Null, stop.Token, () => CliHost.Create(_settings));
            // Let the initial inbox scan settle and the one-second conversion timer run twice.
            await Task.Delay(2200, TestContext.Current.CancellationToken);
            stop.Cancel();
            Assert.Equal(Cli.Success, await watching);
            Assert.Equal(["arrived.jpg"], Directory.EnumerateFiles(_folder, "*.jpg").Select(Path.GetFileName));
            Assert.False(File.Exists(Path.Combine(_folder, "originals", "arrived.jpg")));
        }
    }

    [Fact]
    public async Task Formats_and_presets_are_listed()
    {
        var (code, output, _) = await Run("formats", "heic");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("jpg", output);

        (code, output, _) = await Run("presets");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("to-png", output);
    }

    [Fact]
    public async Task Jpeg_xr_converts_on_windows_and_is_no_download_away_elsewhere()
    {
        var (code, output, _) = await Run("formats", "jxr");

        Assert.Equal(Cli.Success, code);
        Assert.Equal(OperatingSystem.IsWindows(), output.Contains("png, jpg", StringComparison.Ordinal));
        // Elsewhere no download would help (on Windows, FFmpeg adds HEIC and video).
        Assert.Equal(OperatingSystem.IsWindows(), output.Contains("optional engines", StringComparison.Ordinal));
    }

    /// <summary>Adds presets to the settings folder the CLI runs with.</summary>
    private void AddPresets(params Preset[] presets)
    {
        var store = new Morfa.Domain.Settings.UserDataStore(_settings);
        store.Load();
        store.Presets.AddRange(presets);
        store.SaveLibrary();
    }

    [Fact]
    public async Task A_group_is_never_run_listed_or_in_the_way_of_a_conversion_of_the_same_name()
    {
        AddPresets(
            new Preset { Id = "web-group", Name = "Web", Kind = PresetKind.Group, SubPresetIds = ["to-png", "to-webp"] },
            new Preset { Id = "empty-group", Name = "Empty", Kind = PresetKind.Group },
            new Preset { Id = "my-web", Name = "Web", TargetFormat = "jpg" });
        var png = Png("a.png");

        // "Web" is both a group and a conversion: the conversion runs.
        var (code, _, errors) = await Run("convert", png, "--preset", "Web");
        Assert.Equal(Cli.Success, code);
        Assert.True(File.Exists(Path.Combine(_folder, "a.jpg")), errors);

        // A group by its id says what it holds; one with nothing left says so instead of "Use one of: ".
        (code, _, errors) = await Run("convert", png, "--preset", "web-group");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("Use one of: to-png, to-webp", errors);
        (code, _, errors) = await Run("convert", png, "--preset", "Empty");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("no presets left", errors);

        var (_, list, _) = await Run("presets");
        Assert.Contains("my-web", list);
        Assert.DoesNotContain("web-group", list);
    }

    [Fact]
    public async Task Data_files_convert_to_each_other()
    {
        var json = Path.Combine(_folder, "config.json");
        await File.WriteAllTextAsync(json, """{"name": "Morfa", "ports": [80, 443]}""", TestContext.Current.CancellationToken);

        var (code, output, errors) = await Run("convert", json, "--to", "yaml");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.Equal("name: Morfa\nports:\n  - 80\n  - 443\n", await File.ReadAllTextAsync(Path.Combine(_folder, "config.yaml"), TestContext.Current.CancellationToken));

        (code, output, _) = await Run("formats", "json");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("yaml, toml, xml", output);
    }

    [Fact]
    public async Task Help_and_version_need_no_engines()
    {
        var (code, output, _) = await Run("help", "convert");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("--to", output);

        (code, output, _) = await Run("--version");
        Assert.Equal(Cli.Success, code);
        Assert.StartsWith("morfa ", output);
    }

    [Fact]
    public async Task Dry_run_prints_the_route_and_writes_no_output()
    {
        var source = Png("photo.png");

        var (code, output, errors) = await Run("convert", source, "--to", "jpg", "--dry-run");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.Contains("->", output);
        Assert.Contains("png->jpg", output);
        Assert.Contains("no output written", output);
        Assert.False(File.Exists(Path.Combine(_folder, "photo.jpg")));
    }

    [Fact]
    public async Task Dry_run_json_events_have_a_plan_and_no_done()
    {
        var source = Png("photo.png");

        var (code, output, _) = await Run("convert", source, "--to", "jpg", "--dry-run", "--json-events");

        Assert.Equal(Cli.Success, code);
        var events = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonDocument.Parse(line).RootElement).ToList();
        Assert.All(events, e => Assert.Equal(2, e.GetProperty("format").GetInt32()));
        Assert.Contains(events, e => e.GetProperty("event").GetString() == "plan");
        Assert.DoesNotContain(events, e => e.GetProperty("event").GetString() is "done" or "file");
        Assert.False(File.Exists(Path.Combine(_folder, "photo.jpg")));
    }

    [Fact]
    public async Task Json_events_report_each_file_and_then_done()
    {
        var source = Png("photo.png");

        var (code, output, _) = await Run("convert", source, "--to", "jpg", "--json-events");

        Assert.Equal(Cli.Success, code);
        var events = output.Split('\n', StringSplitOptions.RemoveEmptyEntries)
            .Select(line => JsonDocument.Parse(line).RootElement).ToList();
        Assert.Contains(events, e => e.GetProperty("event").GetString() == "file");
        Assert.Equal("done", events[^1].GetProperty("event").GetString());
        Assert.Equal(1, events[^1].GetProperty("converted").GetInt32());
        Assert.True(File.Exists(Path.Combine(_folder, "photo.jpg")));
    }

    [Fact]
    public async Task Run_executes_a_recipe_and_reports_the_output()
    {
        var recipe = Path.Combine(_folder, "recipe.json");
        await File.WriteAllTextAsync(recipe, """
            { "format": 2, "id": "to-jpg", "name": "To JPG",
              "steps": [ { "op": "convert", "to": "jpg" } ] }
            """, TestContext.Current.CancellationToken);
        var source = Png("photo.png");

        var (code, output, errors) = await Run("run", recipe, source, "--json");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(2, json.RootElement.GetProperty("format").GetInt32());
        Assert.Equal("to-jpg", json.RootElement.GetProperty("recipe").GetString());
        Assert.Equal(1, json.RootElement.GetProperty("converted").GetInt32());
        var produced = json.RootElement.GetProperty("outputs")[0].GetString()!;
        Assert.True(File.Exists(produced));
    }

    [Fact]
    public async Task Run_rejects_malformed_recipes_without_crashing()
    {
        var nullSteps = Path.Combine(_folder, "null-steps.json");
        await File.WriteAllTextAsync(nullSteps, """{ "format": 2, "id": "bad", "steps": null }""",
            TestContext.Current.CancellationToken);
        var badPreset = Path.Combine(_folder, "bad-preset.json");
        await File.WriteAllTextAsync(badPreset, """{ "format": 2, "id": "bad", "steps": [ { "op": "preset", "preset": "does-not-exist" } ] }""",
            TestContext.Current.CancellationToken);

        var (code, _, errors) = await Run("run", nullSteps, Png("photo.png"));
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("at least one step", errors);

        (code, _, errors) = await Run("run", badPreset, Png("photo.png"));
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("does-not-exist", errors);
    }

    [Fact]
    public async Task Run_reports_a_partial_failure()
    {
        var recipe = Path.Combine(_folder, "partial.json");
        await File.WriteAllTextAsync(recipe, """
            { "format": 2, "id": "partial", "steps": [ { "op": "convert", "to": "jpg" } ] }
            """, TestContext.Current.CancellationToken);
        var unsupported = Path.Combine(_folder, "bad.xyz");
        await File.WriteAllTextAsync(unsupported, "not a real file", TestContext.Current.CancellationToken);

        var (code, output, _) = await Run("run", recipe, Png("photo.png"), unsupported, "--json");

        Assert.Equal(Cli.SomeFailed, code);
        using var json = JsonDocument.Parse(output);
        Assert.True(json.RootElement.GetProperty("failed").GetInt32() >= 1);
    }

    [Fact]
    public async Task Run_rejects_dry_run_and_json_events()
    {
        var recipe = Path.Combine(_folder, "recipe.json");
        await File.WriteAllTextAsync(recipe, """
            { "format": 2, "id": "simple", "steps": [ { "op": "convert", "to": "jpg" } ] }
            """, TestContext.Current.CancellationToken);

        var (code, _, errors) = await Run("run", recipe, Png("photo.png"), "--dry-run");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("--dry-run", errors);

        (code, _, errors) = await Run("run", recipe, Png("photo.png"), "--json-events");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("--json-events", errors);
    }

    [Fact]
    public async Task Run_names_a_missing_recipe_file()
    {
        var missing = Path.Combine(_folder, "missing-recipe.json");

        var (code, _, errors) = await Run("run", missing, Png("photo.png"));

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains(missing, errors);
    }

    [Fact]
    public async Task Engines_command_lists_packages_and_pins_a_known_one()
    {
        var (code, output, errors) = await Run("engines", "list");
        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.Contains("ffmpeg", output);

        (code, output, errors) = await Run("engines", "pin", "ffmpeg", "7.0");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("7.0", output);

        var store = new UserDataStore(_settings);
        store.Load();
        Assert.Equal("7.0", store.Settings.Engine.PinnedVersions["ffmpeg"]);

        (code, _, errors) = await Run("engines", "pin", "ghost", "1.0");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("ghost", errors);
    }

    [Fact]
    public async Task Config_command_exports_and_imports_a_bundle()
    {
        var path = Path.Combine(_folder, "config.json");

        var (code, output, errors) = await Run("config", "export", path);
        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.True(File.Exists(path));

        (code, output, errors) = await Run("config", "import", path);
        Assert.Equal(Cli.Success, code);
        Assert.Contains("imported", output);
    }

    [Fact]
    public async Task Config_command_refuses_a_newer_bundle()
    {
        var path = Path.Combine(_folder, "newer.json");
        await File.WriteAllTextAsync(path, """{ "schemaVersion": 99, "settings": {}, "presets": [], "profiles": [] }""",
            TestContext.Current.CancellationToken);

        var (code, _, errors) = await Run("config", "import", path);

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("newer version", errors);
    }

    [Fact]
    public async Task Engines_verify_lists_each_component_and_rejects_a_blank_pin()
    {
        var (code, output, _) = await Run("engines", "verify");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("not installed", output);

        (code, _, var errors) = await Run("engines", "pin", "ffmpeg", "   ");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("non-empty", errors);
    }

    [Fact]
    public async Task Stats_reports_seeded_history_as_json()
    {
        var store = new UserDataStore(_settings);
        store.Load();
        store.AddHistory(new HistoryEntry
        {
            JobId = "s1",
            PresetName = "PNG",
            PresetId = "png",
            State = JobState.Completed,
            Sources = ["a.jpg"],
            Outputs = ["a.png"],
            BytesIn = 100,
            BytesOut = 40,
            FinishedAt = DateTime.Now,
        });
        store.AddHistory(new HistoryEntry
        {
            JobId = "s2",
            PresetName = "PDF",
            PresetId = "pdf",
            State = JobState.Failed,
            Sources = ["b.jpg"],
            Outputs = [],
            FinishedAt = DateTime.Now,
        });

        var (code, output, errors) = await Run("stats", "--json");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(2, json.RootElement.GetProperty("total").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("succeeded").GetInt32());
        Assert.Equal(1, json.RootElement.GetProperty("failed").GetInt32());
        Assert.Equal("png", json.RootElement.GetProperty("topFormat").GetString());
        Assert.Equal(100, json.RootElement.GetProperty("bytesIn").GetInt32());
        Assert.Equal(40, json.RootElement.GetProperty("bytesOut").GetInt32());
        Assert.Equal(2, json.RootElement.GetProperty("thisWeek").GetInt32());
    }

    [Fact]
    public async Task Batch_runs_all_jobs_and_continues_after_a_failure()
    {
        var first = Png("one.png");
        var bad = Path.Combine(_folder, "bad.xyz");
        await File.WriteAllTextAsync(bad, "not a picture", TestContext.Current.CancellationToken);
        var third = Png("two.png");
        var manifest = Path.Combine(_folder, "jobs.json");
        string J(string p) => p.Replace('\\', '/');
        await File.WriteAllTextAsync(manifest, $$"""
            { "format": 1, "jobs": [
                { "files": ["{{J(first)}}"], "to": "jpg" },
                { "files": ["{{J(bad)}}"], "to": "jpg" },
                { "files": ["{{J(third)}}"], "to": "webp" }
            ] }
            """, TestContext.Current.CancellationToken);

        var (code, output, _) = await Run("batch", manifest);

        Assert.Equal(Cli.SomeFailed, code);
        Assert.Contains("Job 1", output);
        Assert.True(File.Exists(Path.Combine(_folder, "one.jpg")));
        Assert.True(File.Exists(Path.Combine(_folder, "two.webp")));
    }

    [Fact]
    public async Task Batch_dry_run_writes_nothing_and_a_bad_manifest_is_a_usage_error()
    {
        var source = Png("photo.png");
        var manifest = Path.Combine(_folder, "jobs.json");
        var sourceJson = source.Replace('\\', '/');
        await File.WriteAllTextAsync(manifest, $$"""
            { "format": 1, "jobs": [ { "files": ["{{sourceJson}}"], "to": "jpg" } ] }
            """, TestContext.Current.CancellationToken);

        var (code, output, _) = await Run("batch", manifest, "--dry-run");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("Dry run", output);
        Assert.False(File.Exists(Path.Combine(_folder, "photo.jpg")));

        await File.WriteAllTextAsync(manifest, """{ "format": 99, "jobs": [] }""", TestContext.Current.CancellationToken);
        (code, _, var errors) = await Run("batch", manifest);
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("unsupported manifest format", errors);
    }

    [Fact]
    public async Task Batch_bad_target_counts_as_failed_in_json()
    {
        var source = Png("photo.png");
        var manifest = Path.Combine(_folder, "jobs.json");
        var sourceJson = source.Replace('\\', '/');
        await File.WriteAllTextAsync(manifest, $$"""
            { "format": 1, "jobs": [ { "files": ["{{sourceJson}}"], "to": "nope" } ] }
            """, TestContext.Current.CancellationToken);

        var (code, output, _) = await Run("batch", manifest, "--json");

        Assert.Equal(Cli.SomeFailed, code);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(1, json.RootElement.GetProperty("failed").GetInt32());
        Assert.Equal(0, json.RootElement.GetProperty("converted").GetInt32());
    }

    [Fact]
    public async Task Batch_rejects_malformed_manifest_fields()
    {
        var manifest = Path.Combine(_folder, "jobs.json");
        await File.WriteAllTextAsync(manifest, """{ "format": 1, "jobs": [ { "files": [123], "to": "jpg" } ] }""",
            TestContext.Current.CancellationToken);

        var (code, _, errors) = await Run("batch", manifest);
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("job 1", errors);

        await File.WriteAllTextAsync(manifest, """{ "format": 1, "jobs": [ { "files": ["a.png"], "to": "jpg", "output": 123 } ] }""",
            TestContext.Current.CancellationToken);
        (code, _, errors) = await Run("batch", manifest);
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("malformed", errors);
    }

    [Fact]
    public async Task Completions_print_a_script_per_shell()
    {
        foreach (var shell in new[] { "powershell", "bash", "zsh" })
        {
            var (code, output, errors) = await Run("completions", shell);
            Assert.Equal(Cli.Success, code);
            Assert.Equal("", errors);
            Assert.Contains("morfa", output);
            Assert.Contains("convert", output);
            Assert.Contains("--to", output);
            foreach (var command in new[] { "stats", "batch", "completions", "engines", "config", "doctor", "queue", "run" })
                Assert.Contains(command, output);
        }

        var (badCode, _, badErrors) = await Run("completions", "fish");
        Assert.Equal(Cli.UsageError, badCode);
        Assert.Contains("Unknown shell", badErrors);
    }

    [Fact]
    public async Task Doctor_reports_a_clean_machine_and_accepts_fix()
    {
        var (code, output, errors) = await Run("doctor");
        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.Contains("settings", output);
        Assert.Contains("engines", output);
        Assert.Contains("queue", output);

        (code, output, _) = await Run("doctor", "--fix");
        Assert.Equal(Cli.Success, code);
        Assert.Contains("created settings.json with defaults", output);
        Assert.True(File.Exists(Path.Combine(_settings, "settings.json")));
    }

    [Fact]
    public async Task Doctor_fails_on_a_broken_settings_file()
    {
        await File.WriteAllTextAsync(Path.Combine(_settings, "settings.json"), "{ not json",
            TestContext.Current.CancellationToken);

        var (code, output, errors) = await Run("doctor");

        Assert.NotEqual(Cli.Success, code);
        Assert.Contains("settings.json", output);
        Assert.Contains("settings backup", output);
        Assert.Contains("check(s) failed", errors);
    }

    [Fact]
    public async Task Queue_command_lists_pauses_and_resumes_a_saved_job()
    {
        var store = new JobStore(_settings);
        var source = Png("photo.png");
        var snapshot = JobSnapshot.From(new ConversionJob([source], new Preset { TargetFormat = "jpg" }, "JPG"));
        store.Upsert(snapshot);

        var (code, output, errors) = await Run("queue", "list");
        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        Assert.Contains(snapshot.Id, output);
        Assert.Contains("Queued", output);

        (code, output, errors) = await Run("queue", "pause", snapshot.Id);
        Assert.Equal(Cli.Success, code);
        Assert.Contains("(paused)", output);
        Assert.True(store.Load().Jobs.Single().Paused);

        (code, output, errors) = await Run("queue", "resume", snapshot.Id);
        Assert.Equal(Cli.Success, code);
        Assert.Contains("(waiting)", output);
        Assert.False(store.Load().Jobs.Single().Paused);

        (code, output, _) = await Run("queue", "clear");
        Assert.Equal(Cli.Success, code);
        Assert.Empty(store.Load().Jobs);
    }

    [Fact]
    public async Task Queue_edits_are_refused_when_persistence_is_off()
    {
        var store = new UserDataStore(_settings);
        store.Load();
        store.Settings.Queue.Persist = false;
        store.SaveSettings();

        var (code, _, errors) = await Run("queue", "pause", "some-id");

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("turned off", errors);
    }

    [Fact]
    public async Task Queue_command_rejects_an_unknown_action()
    {
        var (code, _, errors) = await Run("queue", "delete");

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("Unknown queue action", errors, StringComparison.OrdinalIgnoreCase);

        (code, _, errors) = await Run("queue", "clear", "some-id");
        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("takes no job id", errors);
    }

    [Fact]
    public async Task Case_distinct_inputs_are_both_converted_and_exact_duplicates_are_removed()
    {
        var lower = Png("photo.png");
        if (File.Exists(Path.Combine(_folder, "PHOTO.png")))
        {
            Assert.Skip("The temporary volume is case-insensitive.");
            return;
        }
        var upper = Png("PHOTO.png");
        var outputFolder = Path.Combine(_folder, "out");

        var (code, output, errors) = await Run("convert", lower, upper, lower, "--to", "jpg", "-o", outputFolder, "--json");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(2, json.RootElement.GetProperty("converted").GetInt32());
        Assert.Equal(2, json.RootElement.GetProperty("files").GetArrayLength());
        var outputPaths = json.RootElement.GetProperty("files").EnumerateArray()
            .Select(file => file.GetProperty("outputs")[0].GetString()!).ToArray();
        Assert.Equal(2, outputPaths.Distinct(StringComparer.OrdinalIgnoreCase).Count());
        Assert.All(outputPaths, path => Assert.True(File.Exists(path)));
    }

    [Fact]
    public async Task Unicode_spaces_and_quotes_stay_in_a_single_input_argument()
    {
        var name = OperatingSystem.IsWindows() ? "한글 report's 100%.png" : "한글 report's \"quoted\" 100%.png";
        var source = Png(name);
        var outputFolder = Path.Combine(_folder, "결과 output's");

        var (code, output, errors) = await Run("convert", source, "--to", "jpg", "-o", outputFolder, "--json");

        Assert.Equal(Cli.Success, code);
        Assert.Equal("", errors);
        using var json = JsonDocument.Parse(output);
        Assert.Equal(1, json.RootElement.GetProperty("converted").GetInt32());
        var result = json.RootElement.GetProperty("files")[0].GetProperty("outputs")[0].GetString();
        Assert.NotNull(result);
        Assert.Equal(outputFolder, Path.GetDirectoryName(result));
        Assert.Contains("한글 report's", Path.GetFileName(result));
        Assert.True(File.Exists(result));
        Assert.True(File.Exists(source));
    }

    [Fact]
    public async Task Refuses_tool_presets()
    {
        var source = Png("photo.png");
        var (code, _, errors) = await Run("convert", source, "--preset", "tool-crop");

        Assert.Equal(Cli.UsageError, code);
        Assert.Contains("is an interactive tool, not a conversion", errors);
    }
}
