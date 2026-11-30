using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using AwesomeAssertions;
using NUnit.Framework;
using Plotly.Blazor.LayoutLib;
using Plotly.Blazor.Traces;

namespace Plotly.Blazor.Tests;

/// <summary>
///     Covers the binary encoding of numeric data arrays (optimization level 5).
/// </summary>
/// <remarks>
///     <para>
///         The whole value of this step depends on it declining to encode anything it cannot represent
///         exactly, because a wrong encoding does not fail loudly — it draws a wrong chart. These tests
///         therefore spend most of their attention on the fallbacks, not on the happy path.
///     </para>
///     <para>
///         They are skipped unless the library was built with level 5, so the suite stays meaningful at
///         every level: <c>$env:PlotlyOptLevel='5'; dotnet test Plotly.Blazor.Tests</c>
///     </para>
/// </remarks>
[TestFixture]
public class BinaryDataConverterTests
{
    /// <summary>Matches the threshold in <c>BinaryDataConverter</c>.</summary>
    private const int Threshold = 64;

    [SetUp]
    public void SkipUnlessBinaryDataIsCompiledIn()
    {
        if (ActiveOptimizations.WireFormatVariant != "opt5")
        {
            Assert.Ignore("built without PLOTLY_OPT5_BINARY_DATA; run with PlotlyOptLevel=5");
        }
    }

    private static string Serialize(ITrace trace) =>
        JsonSerializer.Serialize(trace.PrepareJsInterop(PlotlyJsInterop.SerializerOptions), Web);

    private static string Serialize(Layout layout) =>
        JsonSerializer.Serialize(layout.PrepareJsInterop(PlotlyJsInterop.SerializerOptions), Web);

    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    private static List<object> Doubles(int count) =>
        Enumerable.Range(0, count).Select(i => (object)(i * 0.5)).ToList();

    // ---- happy path -----------------------------------------------------------------------------

    [Test]
    public void EncodesHomogeneousDoubleArrays()
    {
        var json = Serialize(new Scatter { X = Doubles(Threshold) });

        json.Should().Contain("\"dtype\":\"f8\"").And.Contain("\"bdata\":");
    }

    [Test]
    public void EncodedArrayRoundTripsToTheOriginalValues()
    {
        var values = Doubles(Threshold);

        var json = Serialize(new Scatter { X = values });
        var bdata = JsonDocument.Parse(json).RootElement.GetProperty("x").GetProperty("bdata").GetString();
        var decoded = MemoryMarshalDecode(Convert.FromBase64String(bdata!));

        decoded.Should().Equal(values.Select(Convert.ToDouble));
    }

    [Test]
    public void EncodesIntegralTypesThatFitExactly()
    {
        var values = Enumerable.Range(0, Threshold).Select(i => (object)i).ToList();

        Serialize(new Scatter { X = values }).Should().Contain("\"bdata\":");
    }

    // ---- threshold ------------------------------------------------------------------------------

    [TestCase(0)]
    [TestCase(1)]
    [TestCase(Threshold - 1)]
    public void KeepsShortArraysAsText(int count)
    {
        var json = Serialize(new Scatter { X = Doubles(count) });

        json.Should().NotContain("bdata");
    }

    [TestCase(Threshold)]
    [TestCase(Threshold + 1)]
    [TestCase(Threshold * 4)]
    public void EncodesArraysAtOrAboveTheThreshold(int count)
    {
        Serialize(new Scatter { X = Doubles(count) }).Should().Contain("bdata");
    }

    // ---- fallbacks: one bad element has to disqualify the whole array ---------------------------

    private static IEnumerable<TestCaseData> DisqualifyingValues()
    {
        yield return new TestCaseData(null, "null").SetName("falls back on null");
        yield return new TestCaseData("text", "string").SetName("falls back on a string");
        yield return new TestCaseData(true, "bool").SetName("falls back on a bool");
        yield return new TestCaseData(new DateTime(2026, 8, 18), "DateTime").SetName("falls back on a DateTime");
        yield return new TestCaseData(1.5m, "decimal").SetName("falls back on a decimal");
        yield return new TestCaseData(long.MaxValue, "long past 2^53").SetName("falls back on a long past 2^53");
        yield return new TestCaseData(-(1L << 53) - 1, "long below -2^53").SetName("falls back on a long below -2^53");
    }

    [TestCaseSource(nameof(DisqualifyingValues))]
    public void FallsBackToTextWhenTheLastElementCannotBeRepresented(object value, string because)
    {
        var values = Doubles(Threshold * 2);
        values[^1] = value;

        var json = Serialize(new Scatter { X = values });

        json.Should().NotContain("bdata", $"a {because} anywhere in the array disqualifies all of it");
    }

    [TestCase(double.NaN)]
    [TestCase(double.PositiveInfinity)]
    [TestCase(double.NegativeInfinity)]
    public void NonFiniteValuesAreNotEncodedAndKeepThrowing(double value)
    {
        // A NaN inside a Float64Array would be perfectly legal and plotly would draw it as a gap, so
        // encoding it would turn a chart that throws today into a chart that renders. That is arguably an
        // improvement, but it is not this step's business: level 5 is meant to change how numbers travel,
        // not which inputs are accepted. The value therefore goes to the text path, which refuses it - the
        // same ArgumentException as before, at the same point.
        var values = Doubles(Threshold * 2);
        values[^1] = value;

        var act = () => Serialize(new Scatter { X = values });

        act.Should().Throw<ArgumentException>();
    }

    [Test]
    public void FallsBackOnNestedLists()
    {
        // A heatmap z is a list of rows. Encoding the outer list would destroy the shape.
        var rows = Enumerable.Range(0, Threshold)
            .Select(_ => (object)new List<object> { 1.0, 2.0 })
            .ToList();

        var json = Serialize(new HeatMap { Z = rows });

        json.Should().NotContain("bdata");
    }

    [Test]
    public void LongsExactlyOnTheBoundaryAreStillEncoded()
    {
        var values = Doubles(Threshold);
        values[0] = 1L << 53;
        values[1] = -(1L << 53);

        Serialize(new Scatter { X = values }).Should().Contain("bdata");
    }

    // ---- the attribute exclusion ----------------------------------------------------------------

    [Test]
    public void DoesNotEncodeAttributesThatCannotDecodeTheSpec()
    {
        // autotickangles is an info_array of free length in plotly's schema, and the info_array coerce
        // function does not call isTypedArraySpec - an encoded value would simply be dropped.
        var layout = new Layout
        {
            XAxis = [new XAxis { AutoTickAngles = Doubles(Threshold * 2) }]
        };

        var json = Serialize(layout);

        json.Should().Contain("autotickangles").And.NotContain("bdata");
    }

    [Test]
    public void TheExclusionDoesNotLeakToTheNextProperty()
    {
        // The suppression is a thread-static depth counter, so a leak would silently disable the encoding
        // for everything serialized afterwards.
        var layout = new Layout
        {
            XAxis = [new XAxis { AutoTickAngles = Doubles(Threshold * 2), TickVals = Doubles(Threshold * 2) }]
        };

        var json = Serialize(layout);

        json.Should().Contain("bdata", "tickvals is a data_array and must still be encoded");
    }

    private static double[] MemoryMarshalDecode(byte[] bytes) =>
        System.Runtime.InteropServices.MemoryMarshal.Cast<byte, double>(bytes).ToArray();
}
