#if PLOTLY_OPT5_BINARY_DATA
using System;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.InteropServices;
using System.Text.Json;
using System.Text.Json.Serialization;

#pragma warning disable 1591

namespace Plotly.Blazor
{
    // OPT5: writes homogeneous numeric data arrays as plotly's typed array spec, {"dtype":"f8","bdata":...},
    // instead of a list of json numbers. plotly.js decodes that straight into a Float64Array.
    //
    // WHY THIS IS A FACTORY AND NOT A JsonConverter<IList<object>>
    //
    // PlotlyConverter<T>.Write hands each property value to the serializer as 'object', so converters are
    // resolved against the runtime type List<object>, not against the declared property type
    // IList<object>. A closed JsonConverter<IList<object>> is therefore never called for trace data - it
    // silently does nothing while looking correct. DataArrayConverterResolutionTests pins that down.
    //
    // WHICH ATTRIBUTES MAY RECEIVE THIS FORM
    //
    // Determined from the plotly.js 4.3.1 source (src/lib/coerce.js) rather than from documentation: the guard
    // isTypedArraySpec is honoured in the coerce functions of the valTypes data_array, number, integer,
    // color, angle and any, plus the generic arrayOk path. It is NOT honoured for enumerated, boolean,
    // string, colorlist, colorscale, subplotid, flaglist and info_array.
    //
    // A homogeneous numeric array of 64 or more elements can only legitimately belong to one of the
    // accepting valTypes - a numeric array in a string, boolean or enumerated attribute is invalid input in
    // the first place, and colorscale and colorlist values are nested lists or strings, which fall through
    // to the text path anyway. The fixed-length info_array attributes (range, domain, insiderange,
    // dtickrange) hold two elements and can never reach the threshold.
    //
    // That leaves exactly one real gap in the coercion path, handled by name in PlotlyPropertyPlan:
    // autotickangles is an info_array with a free length whose items are angles, so a long numeric list is
    // legal there and would not be decoded. See BinaryDataScope.
    //
    // EXTENDTRACE AND PREPENDTRACE DEPEND ON THE JAVASCRIPT SIDE
    //
    // After a React or NewPlot carrying the spec, gd.data[i].x IS the {dtype, bdata} object - gd.data holds
    // the untouched input, the decoded Float64Array only exists in gd._fullData. Plotly.extendTraces takes
    // its target from gd.data and rejects it ("cannot extend missing or non-array attribute: x"), and it
    // also requires target.constructor === insert.constructor. normalizeForExtend in plotly-interop-*.js
    // decodes the target and converts the insert before delegating; without it, encoded traces cannot be
    // extended or prepended.
    internal class BinaryDataConverter : JsonConverterFactory
    {
        // Below this, the text form is both smaller and faster: 11 base64 bytes per double against roughly
        // 4 to 7 characters for a rounded number, plus the object wrapper.
        public const int MinimumLength = 64;

        // float64 loses integer precision past this, so a larger magnitude has to stay text.
        private const long MaxExactInteger = 1L << 53;

        public override bool CanConvert(Type typeToConvert) =>
            typeof(IList<object>).IsAssignableFrom(typeToConvert) && typeToConvert != typeof(string);

        public override JsonConverter CreateConverter(Type typeToConvert, JsonSerializerOptions options) =>
            new Inner();

        private sealed class Inner : JsonConverter<IList<object>>
        {
            public override IList<object> Read(ref Utf8JsonReader reader, Type typeToConvert, JsonSerializerOptions options) =>
                // Reading is the deserialization path, which the library only uses for event payloads coming
                // back from plotly. Those never carry the typed array form.
                JsonSerializer.Deserialize<List<object>>(ref reader, StripSelf(options));

            public override void Write(Utf8JsonWriter writer, IList<object> value, JsonSerializerOptions options)
            {
                if (value.Count >= MinimumLength && !BinaryDataScope.IsSuppressed)
                {
                    var buffer = ArrayPool<double>.Shared.Rent(value.Count);
                    try
                    {
                        if (TryFill(value, buffer))
                        {
                            writer.WriteStartObject();
                            writer.WriteString("dtype", "f8");

                            // Straight into the writer, no intermediate base64 string. On a million points
                            // that difference alone was worth 5x in the original measurements.
                            // Byte order is the platform's, which is little-endian on every target this
                            // library runs on, browsers and WASM included - the same assumption JavaScript's
                            // own typed arrays make.
                            writer.WriteBase64String("bdata",
                                MemoryMarshal.AsBytes<double>(buffer.AsSpan(0, value.Count)));
                            writer.WriteEndObject();
                            return;
                        }
                    }
                    finally
                    {
                        ArrayPool<double>.Shared.Return(buffer);
                    }
                }

                writer.WriteStartArray();
                foreach (var item in value)
                {
                    JsonSerializer.Serialize(writer, item, options);
                }
                writer.WriteEndArray();
            }

            /// <summary>
            ///     Copies the list into <paramref name="buffer"/> as doubles, or gives up on the first element
            ///     that cannot be represented exactly.
            /// </summary>
            /// <remarks>
            ///     Everything that must fall back to the text path: null, NaN, infinity, strings, bool,
            ///     DateTime, nested lists, decimal (which can hold values a double cannot), and integers
            ///     outside the exactly representable range of a double.
            /// </remarks>
            private static bool TryFill(IList<object> list, double[] buffer)
            {
                for (var i = 0; i < list.Count; i++)
                {
                    switch (list[i])
                    {
                        case double item when !double.IsNaN(item) && !double.IsInfinity(item):
                            buffer[i] = item;
                            break;
                        case float item when !float.IsNaN(item) && !float.IsInfinity(item):
                            buffer[i] = item;
                            break;
                        case int item:
                            buffer[i] = item;
                            break;
                        case short item:
                            buffer[i] = item;
                            break;
                        case byte item:
                            buffer[i] = item;
                            break;
                        case sbyte item:
                            buffer[i] = item;
                            break;
                        case ushort item:
                            buffer[i] = item;
                            break;
                        case uint item:
                            buffer[i] = item;
                            break;
                        case long item when item >= -MaxExactInteger && item <= MaxExactInteger:
                            buffer[i] = item;
                            break;
                        case ulong item when item <= MaxExactInteger:
                            buffer[i] = item;
                            break;
                        default:
                            return false;
                    }
                }

                return true;
            }

            private static JsonSerializerOptions StripSelf(JsonSerializerOptions options)
            {
                var copy = new JsonSerializerOptions(options);
                for (var i = copy.Converters.Count - 1; i >= 0; i--)
                {
                    if (copy.Converters[i] is BinaryDataConverter)
                    {
                        copy.Converters.RemoveAt(i);
                    }
                }

                return copy;
            }
        }
    }

    // Turns the binary encoding off for the duration of one property.
    //
    // A JsonConverter gets no information about the property it is writing, so the decision has to be made
    // by the caller that does know: PlotlyConverter<T>.Write. Serialization runs synchronously on one
    // thread, which is what makes a thread-static depth counter sound here. The counter rather than a bool
    // is for nesting - a blacklisted property may contain further lists.
    internal static class BinaryDataScope
    {
        // Json property names whose plotly attribute does not decode the typed array spec even though a long
        // numeric list is legal for it. Keyed on the json name, which is what plotly sees.
        //
        // autotickangles is an info_array with a free length holding angles. The info_array coerce function
        // in plotly.js does not call isTypedArraySpec, so the encoded form would be dropped.
        private static readonly HashSet<string> Excluded = new(StringComparer.Ordinal)
        {
            "autotickangles"
        };

        [ThreadStatic] private static int depth;

        public static bool IsSuppressed => depth > 0;

        public static bool IsExcluded(string jsonPropertyName) => Excluded.Contains(jsonPropertyName);

        public static void Enter() => depth++;

        public static void Exit() => depth--;
    }
}
#endif
