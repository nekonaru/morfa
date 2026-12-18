// Obsidian Canvas to Markdown: node order kept, groups as headings.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class CanvasTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    [Fact]
    public async Task A_board_becomes_markdown_in_node_order()
    {
        var dir = fx.NewFolder();
        var canvas = Path.Combine(dir, "board.canvas");
        File.WriteAllText(canvas, """
            {
              "nodes": [
                { "id": "g", "type": "group", "label": "Project notes", "x": 0, "y": 0, "width": 400, "height": 300 },
                { "id": "t", "type": "text", "text": "First idea", "x": 0, "y": 0, "width": 200, "height": 100 },
                { "id": "f", "type": "file", "file": "docs/spec.md", "x": 0, "y": 120, "width": 200, "height": 100 },
                { "id": "l", "type": "link", "url": "https://example.com", "x": 0, "y": 240, "width": 200, "height": 100 }
              ],
              "edges": []
            }
            """);

        var job = await fx.ConvertAsync([canvas], new Preset { TargetFormat = "md" });

        Assert.Equal(JobState.Completed, job.State);
        var markdown = File.ReadAllText(job.Outputs.Single());
        var group = markdown.IndexOf("## Project notes", StringComparison.Ordinal);
        var idea = markdown.IndexOf("First idea", StringComparison.Ordinal);
        var file = markdown.IndexOf("[spec.md](docs/spec.md)", StringComparison.Ordinal);
        var link = markdown.IndexOf("[https://example.com](https://example.com)", StringComparison.Ordinal);
        Assert.True(group >= 0 && group < idea && idea < file && file < link, markdown);
    }

    [Fact]
    public async Task A_file_that_is_not_a_canvas_is_refused()
    {
        var dir = fx.NewFolder();
        var canvas = Path.Combine(dir, "bad.canvas");
        File.WriteAllText(canvas, """{ "nodes": "nope" }""");

        var job = await fx.ConvertAsync([canvas], new Preset { TargetFormat = "md" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
