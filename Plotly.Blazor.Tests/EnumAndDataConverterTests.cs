using System;
using System.Collections.Generic;
using System.Linq;
using System.Runtime.InteropServices;
using System.Text.Json;
using AwesomeAssertions;
using NUnit.Framework;
using Plotly.Blazor.Traces;

namespace Plotly.Blazor.Tests;

public enum ByteEnum : byte { A }
public enum SByteEnum : sbyte { A }
public enum ShortEnum : short { A }
public enum UShortEnum : ushort { A }
public enum UIntEnum : uint { A }
public enum LongEnum : long { A }
public enum ULongEnum : ulong { A }
public enum PlainEnum { FirstValue, SecondValue }

/// <summary>EnumConverter reads what plotly sends back and writes what plotly accepts, for every underlying enum type.</summary>
public class EnumConverterTests
{
    private static readonly JsonSerializerOptions Numbers = new() { Converters = { new EnumConverter(null, allowIntegerValues: true) } };
    private static readonly JsonSerializerOptions Attribute = new() { Converters = { new EnumConverter() } };

    [TestCase((ByteEnum)200)]
    [TestCase((SByteEnum)(-5))]
    [TestCase((ShortEnum)(-300))]
    [TestCase((UShortEnum)60000)]
    [TestCase((UIntEnum)4000000000)]
    [TestCase((LongEnum)(-5000000000))]
    [TestCase((ULongEnum)10000000000000000000)]
    [TestCase((PlainEnum)42)]
    public void UndefinedValues_RoundTripAsNumbers_WhenIntegersAreAllowed<T>(T value) where T : struct, Enum
    {
        var json = JsonSerializer.Serialize(value, Numbers);

        json.Should().Be(Convert.ToDecimal(value).ToString(System.Globalization.CultureInfo.InvariantCulture));
        JsonSerializer.Deserialize<T>(json, Numbers).Should().Be(value);
        JsonSerializer.Deserialize<T?>(json, Numbers).Should().Be(value);
    }

    [Test]
    public void ANumberOutOfRangeOfTheEnumType_IsRejected()
    {
        FluentActions.Invoking(() => JsonSerializer.Deserialize<ByteEnum>("300", Numbers)).Should().Throw<JsonException>();
    }

    [Test]
    public void TheParameterlessConverter_UsedByTheAttributes_RejectsNumbersBothWays()
    {
        FluentActions.Invoking(() => JsonSerializer.Deserialize<PlainEnum>("1", Attribute)).Should().Throw<JsonException>();
        FluentActions.Invoking(() => JsonSerializer.Serialize((PlainEnum)42, Attribute)).Should().Throw<JsonException>();
    }

    [Test]
    public void NamesAreRead_CaseInsensitively_AndWrittenWithTheNamingPolicy()
    {
        var camel = new JsonSerializerOptions { Converters = { new EnumConverter(JsonNamingPolicy.CamelCase) } };

        JsonSerializer.Serialize(PlainEnum.SecondValue, camel).Should().Be("\"secondValue\"");
        JsonSerializer.Deserialize<PlainEnum>("\"SECONDVALUE\"", camel).Should().Be(PlainEnum.SecondValue);
        JsonSerializer.Deserialize<TestEnum>("\"NOTDEFAULT\"", Attribute).Should().Be(TestEnum.Enum2);
        FluentActions.Invoking(() => JsonSerializer.Deserialize<PlainEnum>("\"third\"", camel)).Should().Throw<JsonException>().WithMessage("*third*");
        FluentActions.Invoking(() => JsonSerializer.Deserialize<PlainEnum>("[]", camel)).Should().Throw<JsonException>();
    }

    [Test]
    public void Flags_AreReadFromPlusSeparatedNames_CaseInsensitively()
    {
        JsonSerializer.Deserialize<TestFlag>("\"enum1+ENUM2\"", Attribute).Should().Be(TestFlag.EnumOne | TestFlag.EnumTwo);
        JsonSerializer.Deserialize<Traces.ScatterLib.ModeFlag>("\"lines+markers\"").Should().Be(Traces.ScatterLib.ModeFlag.Lines | Traces.ScatterLib.ModeFlag.Markers);
        FluentActions.Invoking(() => JsonSerializer.Deserialize<TestFlag>("\"enum1+nope\"", Attribute)).Should().Throw<JsonException>().WithMessage("*nope*");
    }

    [Test]
    public void Flags_WithAnUndefinedBit_FallBackToTheNumber()
    {
        JsonSerializer.Serialize(TestFlag.EnumOne | (TestFlag)64, Numbers).Should().Be("66");
    }

    [Test]
    public void CanConvert_EnumsAndNullableEnums_Only()
    {
        var converter = new EnumConverter();

        converter.CanConvert(typeof(PlainEnum)).Should().BeTrue();
        converter.CanConvert(typeof(PlainEnum?)).Should().BeTrue();
        converter.CanConvert(typeof(int?)).Should().BeFalse();
        converter.CanConvert(typeof(string)).Should().BeFalse();
    }
}

/// <summary>The typed array encoding (level 5) for every numeric element type, and reading data arrays back.</summary>
public class BinaryDataElementTypeTests
{
    [SetUp]
    public void SkipUnlessBinaryDataIsCompiledIn()
    {
        if (ActiveOptimizations.WireFormatVariant != "opt5")
        {
            Assert.Ignore("built without PLOTLY_OPT5_BINARY_DATA");
        }
    }

    private static readonly Func<int, object>[] Kinds =
    [
        i => (float)i + 0.5f, i => (short)-i, i => (byte)i, i => (sbyte)-i, i => (ushort)i, i => (uint)i, i => (long)i, i => (ulong)i, i => (double)i
    ];

    [Test]
    public void MixedNumericTypes_AreEncodedAsTheExactDoubles()
    {
        var values = Enumerable.Range(0, 72).Select(i => Kinds[i % Kinds.Length](i)).ToList();

        var json = JsonSerializer.Serialize(new Scatter { X = values }.PrepareJsInterop(PlotlyJsInterop.SerializerOptions));
        var bdata = JsonDocument.Parse(json).RootElement.GetProperty("x").GetProperty("bdata").GetString();

        MemoryMarshal.Cast<byte, double>(Convert.FromBase64String(bdata!)).ToArray().Should().Equal(values.Select(Convert.ToDouble));
    }

    [TestCase(float.NaN)]
    [TestCase(ulong.MaxValue)]
    public void AValueThatIsNoExactFiniteDouble_KeepsTheListAsText(object last)
    {
        var values = Enumerable.Range(0, 70).Select(i => (object)i).Append(last).ToList();

        Action write = () => JsonSerializer.Serialize(new Scatter { X = values }.PrepareJsInterop(PlotlyJsInterop.SerializerOptions));

        if (last is float)
        {
            write.Should().Throw<ArgumentException>("NaN is not valid json, as before the encoding");
        }
        else
        {
            JsonSerializer.Serialize(new Scatter { X = values }, PlotlyJsInterop.SerializerOptions).Should().Contain("18446744073709551615]");
        }
    }

    [Test]
    public void DataArrays_AreReadBackAsPlainLists()
    {
        var trace = JsonSerializer.Deserialize<Scatter>("{\"x\":[1,\"a\",null]}", PlotlyJsInterop.SerializerOptions);

        trace!.X.Select(v => v?.ToString()).Should().Equal("1", "a", null);
    }
}
