using System;
using System.Collections.Generic;
using System.Text.Json;
using AwesomeAssertions;
using NUnit.Framework;
using Plotly.Blazor.Traces;

namespace Plotly.Blazor.Tests.Golden;

/// <summary>
///     Characterization tests for the numeric range of the current interop pipeline.
/// </summary>
/// <remarks>
///     <para>
///         <see cref="Extensions.PrepareJsInterop{T}"/> converts every JSON number via
///         <c>JsonElement.GetDecimal()</c>. <see cref="decimal"/> covers roughly 1e-28 to 7.9e28, so
///         <see cref="double"/> data can leave that range in both directions:
///     </para>
///     <list type="bullet">
///         <item>below ~1e-28 the value silently becomes zero and is plotted as zero;</item>
///         <item>above ~7.9e28 the whole interop call dies with a <see cref="FormatException"/>.</item>
///     </list>
///     <para>
///         These tests assert the defect on purpose. They are the tripwire for any change to the
///         pipeline: a fix makes them fail, which forces a deliberate update plus a release note,
///         because affected charts change visibly.
///     </para>
/// </remarks>
[TestFixture]
public class NumberRangeTests
{
    private static string Wire(double value) =>
        WireFormat.Serialize(WireFormat.ReactArguments([new Scatter { X = [value] }], null, null, null));

    [TestCase(1e-28)]
    [TestCase(1.0)]
    [TestCase(7.9e28)]
    public void ValuesInsideTheDecimalRangeSurvive(double value)
    {
        var json = Wire(value);

        json.Should().Contain("\"x\":[");
        ExtractFirstX(json).Should().NotBe("0");
    }

    /// <summary>True once the pipeline stops routing every number through <see cref="decimal"/>.</summary>
    private static bool PassesNumbersThrough => ActiveOptimizations.WireFormatVariant != "baseline";

    [TestCase(1e-29)]
    [TestCase(1e-40)]
    [TestCase(double.Epsilon)]
    public void ValuesBelowTheDecimalRange(double value)
    {
        var json = Wire(value);
        var written = double.Parse(ExtractFirstX(json), System.Globalization.NumberStyles.Float,
            System.Globalization.CultureInfo.InvariantCulture);

        if (PassesNumbersThrough)
        {
            written.Should().Be(value, "the number reaches the browser as the token the serializer wrote");
        }
        else
        {
            // KNOWN DEFECT of the decimal conversion, asserted so a fix cannot land unnoticed.
            written.Should().Be(0d, "values below the decimal range are plotted as zero");
        }
    }

    [TestCase(8e28)]
    [TestCase(1e30)]
    [TestCase(double.MaxValue)]
    public void ValuesAboveTheDecimalRange(double value)
    {
        var act = () => Wire(value);

        if (PassesNumbersThrough)
        {
            act.Should().NotThrow("the number no longer has to fit into a decimal");
        }
        else
        {
            // KNOWN DEFECT of the decimal conversion, asserted so a fix cannot land unnoticed.
            act.Should().Throw<FormatException>("values above the decimal range break the whole call");
        }
    }

    [Test]
    public void NonFiniteValuesThrow()
    {
        // plotly.js expects null for gaps; NaN/Infinity are not valid JSON and STJ refuses them.
        var act = () => Wire(double.NaN);

        act.Should().Throw<Exception>();
    }

    private static string ExtractFirstX(string json)
    {
        var start = json.IndexOf("\"x\":[", StringComparison.Ordinal) + "\"x\":[".Length;
        var end = json.IndexOf(']', start);
        return json[start..end];
    }
}

/// <summary>
///     Documents how System.Text.Json resolves converters for the generated data arrays.
/// </summary>
/// <remarks>
///     The generated classes carry <c>[JsonConverter(typeof(PlotlyConverter))]</c>, and
///     <c>PlotlyConverter&lt;T&gt;.Write</c> hands each property value to the serializer as
///     <see cref="object"/>. The converter is therefore resolved against the <em>runtime</em> type
///     (<c>List&lt;object&gt;</c>), not the declared property type (<c>IList&lt;object&gt;</c>).
///     <para>
///         Consequence: a plain <c>JsonConverter&lt;IList&lt;object&gt;&gt;</c> never runs for trace data.
///         Any converter that wants to see data arrays - for example a binary/bdata encoder - has to be a
///         <see cref="System.Text.Json.Serialization.JsonConverterFactory"/> matching assignable types.
///     </para>
/// </remarks>
[TestFixture]
public class DataArrayConverterResolutionTests
{
    private sealed class MarkerConverter : System.Text.Json.Serialization.JsonConverter<IList<object>>
    {
        public int WriteCount { get; private set; }

        public override IList<object> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
            throw new NotSupportedException();

        public override void Write(Utf8JsonWriter writer, IList<object> value, JsonSerializerOptions options)
        {
            WriteCount++;
            writer.WriteStringValue("intercepted");
        }
    }

    private sealed class MarkerConverterFactory : System.Text.Json.Serialization.JsonConverterFactory
    {
        public int WriteCount;

        public override bool CanConvert(Type typeToConvert) => typeof(IList<object>).IsAssignableFrom(typeToConvert);

        public override System.Text.Json.Serialization.JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            new Inner(this);

        private sealed class Inner(MarkerConverterFactory owner) : System.Text.Json.Serialization.JsonConverter<IList<object>>
        {
            public override IList<object> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                throw new NotSupportedException();

            public override void Write(Utf8JsonWriter writer, IList<object> value, JsonSerializerOptions options)
            {
                owner.WriteCount++;
                writer.WriteStringValue("intercepted");
            }
        }
    }

    private static JsonSerializerOptions OptionsWith(System.Text.Json.Serialization.JsonConverter extra)
    {
        var options = new JsonSerializerOptions
        {
            PropertyNamingPolicy = null,
            DefaultIgnoreCondition = System.Text.Json.Serialization.JsonIgnoreCondition.WhenWritingNull,
            Converters = { new PolymorphicConverter<ITrace>(), new DateTimeConverter(), new DateTimeOffsetConverter() }
        };
        options.Converters.Add(extra);
        return options;
    }

    private static Scatter Trace() => new() { X = [1.0, 2.0, 3.0], Y = [4.0, 5.0, 6.0] };

    [Test]
    public void ClosedGenericConverterDoesNotSeeDataArrays()
    {
        var converter = new MarkerConverter();

        var json = JsonSerializer.Serialize<ITrace>(Trace(), OptionsWith(converter));

        converter.WriteCount.Should().Be(0);
        json.Should().NotContain("intercepted");
    }

    [Test]
    public void ConverterFactorySeesDataArrays()
    {
        var factory = new MarkerConverterFactory();

        var json = JsonSerializer.Serialize<ITrace>(Trace(), OptionsWith(factory));

        factory.WriteCount.Should().Be(2);
        json.Should().Contain("\"x\":\"intercepted\"").And.Contain("\"y\":\"intercepted\"");
    }
}
