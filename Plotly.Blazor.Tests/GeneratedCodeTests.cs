using System.Text.Json;
using AwesomeAssertions;
using NUnit.Framework;
using Plotly.Blazor.Traces;
using Plotly.Blazor.Traces.ScatterLib;

namespace Plotly.Blazor.Tests;

/// <summary>Behavior the generator gives every generated class.</summary>
public class GeneratedCodeTests
{
    [Test]
    public void EqualObjectsWithLists_HaveTheSameHashCode()
    {
        var a = new Line { BackOffArray = [1m, 2m], Width = 2 };
        var b = new Line { BackOffArray = [1m, 2m], Width = 2 };

        a.Equals(b).Should().BeTrue();
        a.GetHashCode().Should().Be(b.GetHashCode(), "equal objects must hash alike, or a dictionary or HashSet loses them");
        new System.Collections.Generic.HashSet<Line> { a }.Contains(b).Should().BeTrue();
    }

    [Test]
    public void AFrame_ChangesOneTraceWithData_OrSeveralWithDataArray()
    {
        var one = JsonSerializer.Serialize(new Frames { Name = "f", Data = new Scatter { Y = [1] } }.PrepareJsInterop(PlotlyJsInterop.SerializerOptions));
        var several = JsonSerializer.Serialize(new Frames { Name = "f", DataArray = [new Scatter { Y = [1] }, new Bar { Y = [2] }] }.PrepareJsInterop(PlotlyJsInterop.SerializerOptions));

        using var oneJson = JsonDocument.Parse(one);
        oneJson.RootElement.GetProperty("data").ValueKind.Should().Be(JsonValueKind.Object, "unchanged; the interop wraps it into a list for plotly.js");

        using var severalJson = JsonDocument.Parse(several);
        var data = severalJson.RootElement.GetProperty("data");
        data.ValueKind.Should().Be(JsonValueKind.Array);
        data[0].GetProperty("type").GetString().Should().Be("scatter");
        data[1].GetProperty("type").GetString().Should().Be("bar");
    }
}
