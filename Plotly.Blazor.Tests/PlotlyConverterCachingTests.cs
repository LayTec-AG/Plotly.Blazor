using System.Collections.Generic;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using NUnit.Framework;

namespace Plotly.Blazor.Tests;

/// <summary>
///     Guards the per-type property metadata cache in <see cref="PlotlyConverter{T}"/>.
/// </summary>
/// <remarks>
///     The cache turned per-object reflection into per-type reflection. These tests cover the parts of
///     that change that a golden file cannot see: that plans are not shared between types, that a warm
///     cache produces the same output as a cold one, and that the edge cases around a missing
///     <c>[Array]</c> counterpart still behave exactly as before.
/// </remarks>
[TestFixture]
public class PlotlyConverterCachingTests
{
    [JsonConverter(typeof(PlotlyConverter))]
    private class FirstShape
    {
        [JsonPropertyName("alpha")] public string Alpha { get; set; }

        [JsonPropertyName("beta")]
        [Array]
        public IList<string> BetaArray { get; set; }

        [JsonPropertyName("beta")] public string Beta { get; set; }
    }

    [JsonConverter(typeof(PlotlyConverter))]
    private class SecondShape
    {
        [JsonPropertyName("gamma")] public string Gamma { get; set; }

        [Subplot] public IList<FirstShape> Items { get; set; }
    }

    /// <summary>An <c>[Array]</c> property whose scalar counterpart does not exist.</summary>
    [JsonConverter(typeof(PlotlyConverter))]
    private class BrokenArrayShape
    {
        [JsonPropertyName("orphan")]
        [Array]
        public IList<string> OrphanArray { get; set; }
    }

    private static JsonSerializerOptions IgnoringNulls => new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull
    };

    [Test]
    public void DifferentTypesDoNotShareTheirPropertyPlan()
    {
        var options = IgnoringNulls;

        var first = JsonSerializer.Serialize(new FirstShape { Alpha = "a", BetaArray = ["b1", "b2"] }, options);
        var second = JsonSerializer.Serialize(new SecondShape { Gamma = "g", Items = [new FirstShape { Alpha = "x" }] }, options);

        first.Should().Be("{\"alpha\":\"a\",\"beta\":[\"b1\",\"b2\"]}");
        second.Should().Be("{\"gamma\":\"g\",\"Items\":{\"alpha\":\"x\"}}");
    }

    [Test]
    public void WarmCacheProducesTheSameOutputAsAColdOne()
    {
        var options = IgnoringNulls;
        var value = new FirstShape { Alpha = "a", BetaArray = ["b1"] };

        var first = JsonSerializer.Serialize(value, options);
        var second = JsonSerializer.Serialize(value, options);
        var third = JsonSerializer.Serialize(value, new JsonSerializerOptions(options));

        second.Should().Be(first);
        third.Should().Be(first);
    }

    [Test]
    public void ScalarCounterpartStillWinsOverTheArrayProperty()
    {
        var json = JsonSerializer.Serialize(
            new FirstShape { Alpha = "a", Beta = "scalar", BetaArray = ["b1", "b2"] }, IgnoringNulls);

        json.Should().Be("{\"alpha\":\"a\",\"beta\":\"scalar\"}");
    }

    [Test]
    public void MissingCounterpartIsIgnoredWhileTheArrayValueIsNull()
    {
        // Preserved behaviour: the counterpart is only looked for once the property is actually written,
        // so a broken type stays silent as long as nobody sets the array.
        var act = () => JsonSerializer.Serialize(new BrokenArrayShape(), IgnoringNulls);

        act.Should().NotThrow();
    }

    [Test]
    public void MissingCounterpartThrowsOnceTheArrayValueIsSet()
    {
        var act = () => JsonSerializer.Serialize(new BrokenArrayShape { OrphanArray = ["x"] }, IgnoringNulls);

        act.Should().Throw<System.ArgumentException>();
    }
}
