using System.Collections.Generic;
using System.Linq;
using System.Text.Json;

namespace Plotly.Blazor.Tests.Golden;

/// <summary>
///     Reproduces the JSON that actually reaches plotly.js, so that the golden tests pin down the
///     wire format rather than just an intermediate representation.
/// </summary>
/// <remarks>
///     Two serialization passes happen today, and both are part of the contract:
///     <list type="number">
///         <item><see cref="Extensions.PrepareJsInterop{T}"/> with the library's own options.</item>
///         <item>Blazor's <c>JSRuntime</c> serializing the resulting object graph.</item>
///     </list>
///     Anything that replaces <see cref="Extensions.PrepareJsInterop{T}"/> has to keep the output of
///     <see cref="React"/> byte-identical, otherwise charts change silently.
/// </remarks>
internal static class WireFormat
{
    /// <summary>
    ///     Blazor serializes interop arguments with <see cref="JsonSerializerDefaults.Web"/>. The real
    ///     <c>JSRuntime</c> adds converters for interop-specific types (<c>DotNetObjectReference</c>,
    ///     <c>byte[]</c>, ...) which none of our payloads use, so this is an accurate stand-in.
    /// </summary>
    private static readonly JsonSerializerOptions JsRuntimeOptions = new(JsonSerializerDefaults.Web);

    /// <summary>
    ///     The argument list of <c>newPlot</c> / <c>react</c>, prepared exactly as
    ///     <see cref="PlotlyJsInterop"/> does it.
    /// </summary>
    public static object[] ReactArguments(
        IList<ITrace> data,
        Layout layout,
        Config config,
        IList<Frames> frames) =>
    [
        data?.Select(trace => trace?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions)).ToList(),
        layout?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions),
        config?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions),
        frames?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions)
    ];

    /// <summary>
    ///     Serializes a prepared interop argument list the way Blazor would.
    /// </summary>
    public static string Serialize(object[] arguments) => JsonSerializer.Serialize(arguments, JsRuntimeOptions);

    /// <summary>
    ///     Re-formats JSON with indentation, preserving property order and the raw number tokens.
    ///     Golden files are stored in this shape so that a failing test produces a reviewable diff
    ///     instead of one endless line.
    /// </summary>
    public static string Pretty(string json)
    {
        using var document = JsonDocument.Parse(json);
        using var stream = new System.IO.MemoryStream();
        using (var writer = new Utf8JsonWriter(stream, new JsonWriterOptions { Indented = true }))
        {
            document.RootElement.WriteTo(writer);
        }

        return System.Text.Encoding.UTF8.GetString(stream.ToArray()).ReplaceLineEndings("\n");
    }
}
