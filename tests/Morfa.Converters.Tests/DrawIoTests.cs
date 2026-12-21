// draw.io: a small diagram with a box, a labelled second box and an edge between them, drawn as SVG.

using Morfa.Domain.Conversion;
using Morfa.Domain.Presets;

namespace Morfa.Converters.Tests;

public class DrawIoTests(EngineFixture fx) : IClassFixture<EngineFixture>
{
    private const string Diagram = """
        <mxfile host="app.diagrams.net">
          <diagram id="page-1" name="Flow">
            <mxGraphModel dx="800" dy="600" grid="1">
              <root>
                <mxCell id="0" />
                <mxCell id="1" parent="0" />
                <mxCell id="start" value="Start" style="rounded=1;fillColor=#dae8fc;strokeColor=#6c8ebf;" vertex="1" parent="1">
                  <mxGeometry x="40" y="40" width="120" height="60" as="geometry" />
                </mxCell>
                <mxCell id="end" value="End" style="fillColor=#d5e8d4;strokeColor=#82b366;" vertex="1" parent="1">
                  <mxGeometry x="240" y="140" width="120" height="60" as="geometry" />
                </mxCell>
                <mxCell id="arrow" style="edgeStyle=orthogonalEdgeStyle;endArrow=classic;" edge="1" source="start" target="end" parent="1">
                  <mxGeometry relative="1" as="geometry" />
                </mxCell>
              </root>
            </mxGraphModel>
          </diagram>
        </mxfile>
        """;

    [Fact]
    public async Task A_diagram_becomes_an_SVG_with_boxes_labels_and_edges()
    {
        var dir = fx.NewFolder();
        var drawio = Path.Combine(dir, "flow.drawio");
        File.WriteAllText(drawio, Diagram);

        var job = await fx.ConvertAsync([drawio], new Preset { TargetFormat = "svg" });

        Assert.True(job.State == JobState.Completed, $"{job.Files[0].ErrorKey} {job.Files[0].ErrorDetail}");
        var svg = File.ReadAllText(job.Outputs.Single());
        Assert.Contains("<svg", svg);
        Assert.Contains("Start", svg);
        Assert.Contains("End", svg);
        Assert.Contains("#dae8fc", svg);
        Assert.Contains("<path", svg);
        Assert.Contains("rx=\"8\"", svg); // the rounded box
    }

    [Fact]
    public async Task A_file_that_is_not_a_diagram_is_refused()
    {
        var dir = fx.NewFolder();
        var drawio = Path.Combine(dir, "fake.drawio");
        File.WriteAllText(drawio, "not xml at all");

        var job = await fx.ConvertAsync([drawio], new Preset { TargetFormat = "svg" });

        Assert.Equal(JobState.Failed, job.State);
    }
}
