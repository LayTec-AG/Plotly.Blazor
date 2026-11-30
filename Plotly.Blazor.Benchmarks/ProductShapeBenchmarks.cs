using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using System.Text.Json.Serialization;
using BenchmarkDotNet.Attributes;
using Plotly.Blazor.LayoutLib;
using Plotly.Blazor.Traces;
using Plotly.Blazor.Traces.ScatterLib;

namespace Plotly.Blazor.Benchmarks;

/// <summary>
///     The call shapes two real products actually use, so the question "does this help us" can be answered
///     with numbers instead of an estimate.
/// </summary>
/// <remarks>
///     <para>
///         Both products are Blazor Server, and neither routes its highest-frequency path through
///         <c>React</c>. The four cases below are modelled on what they really call:
///     </para>
///     <list type="bullet">
///         <item>
///             <c>ScopeReact</c> - a scope chart redraw: 14 channels x 1000 points plus an axis-heavy
///             layout. User-triggered (colour, plot settings, dark mode, mode switch, first render).
///         </item>
///         <item>
///             <c>ScopeCursorRelayout</c> - <c>Relayout(new { shapes = cursor })</c> on every cursor move,
///             throttled to 50 ms. An anonymous object with a handful of shapes, so this is a 20 Hz path
///             carrying a tiny payload.
///         </item>
///         <item>
///             <c>CoreUiRestyle</c> - <c>Restyle(trace, [index])</c>, which carries a full 10 000 point
///             channel through the interop preparation.
///         </item>
///         <item>
///             <c>CoreUiOwnReact</c> - the product's own <c>ReactWithButtons</c>: it serializes the whole
///             chart itself with its own options and parses the bytes in JavaScript, bypassing
///             <c>PrepareJsInterop</c> entirely. 5 traces x 10 000 points, every 10 to 50 ms.
///         </item>
///     </list>
///     <para>
///         Only the first three can benefit from the transport steps; the fourth shows what is left for a
///         product that already implemented its own single pass, and therefore only sees
///         <c>PlotlyConverter</c> improvements.
///     </para>
/// </remarks>
[MemoryDiagnoser]
[MarkdownExporter]
public class ProductShapeBenchmarks
{
    private static readonly JsonSerializerOptions JsRuntimeOptions = new(JsonSerializerDefaults.Web);

    /// <summary>Mirrors the options LayTec.Core's ChartHelperJsInterop builds for its own serialization.</summary>
    private static readonly JsonSerializerOptions ProductOptions = new()
    {
        PropertyNamingPolicy = null,
        DefaultIgnoreCondition = JsonIgnoreCondition.WhenWritingNull,
        Converters = { new PolymorphicConverter<ITrace>(), new DateTimeConverter(), new DateTimeOffsetConverter() }
    };

    private IList<ITrace> scopeTraces;
    private Layout scopeLayout;
    private object cursorRelayout;
    private ITrace restyleTrace;
    private object ownReactPayload;

    [ParamsSource(nameof(OptimizationSteps))]
    public string Optimizations { get; set; }

    public static IEnumerable<string> OptimizationSteps => [ActiveOptimizations.Describe()];

    [GlobalSetup]
    public void Setup()
    {
        scopeTraces = Enumerable.Range(0, 14).Select(i => Channel(i, 1_000)).ToList();
        scopeLayout = AxisHeavyLayout();

        cursorRelayout = new
        {
            shapes = Enumerable.Range(0, 4).Select(i => new Shape
            {
                Type = Plotly.Blazor.LayoutLib.ShapeLib.TypeEnum.Line,
                X0 = 123.45 + i,
                X1 = 123.45 + i,
                Y0 = 0,
                Y1 = 1,
                XRef = "x",
                YRef = "paper"
            }).ToList()
        };

        restyleTrace = Channel(0, 10_000);

        ownReactPayload = new
        {
            Id = "chart",
            Data = Enumerable.Range(0, 5).Select(i => Channel(i, 10_000)).ToList(),
            Layout = AxisHeavyLayout(),
            Config = new Config { Responsive = true },
            Frames = (IList<Frames>)null
        };
    }

    private static ITrace Channel(int seed, int pointCount)
    {
        var random = new Random(seed);
        var x = new List<object>(pointCount);
        var y = new List<object>(pointCount);
        for (var i = 0; i < pointCount; i++)
        {
            // Fixed-point decoded measurement values: a handful of significant digits, not full float noise.
            x.Add(Math.Round(i * 0.01, 2));
            y.Add(Math.Round(random.NextDouble() * 10, 3));
        }

        return new Scatter
        {
            Name = $"Channel {seed}",
            Mode = ModeFlag.Lines,
            X = x,
            Y = y,
            XAxis = "x",
            YAxis = "y"
        };
    }

    private static Layout AxisHeavyLayout() => new()
    {
        Title = new Title { Text = "Scope" },
        ShowLegend = true,
        XAxis = Enumerable.Range(0, 2)
            .Select(i => new XAxis { Title = new Plotly.Blazor.LayoutLib.XAxisLib.Title { Text = $"x{i}" }, ShowSpikes = true })
            .ToList(),
        YAxis = Enumerable.Range(0, 2)
            .Select(i => new YAxis { Title = new Plotly.Blazor.LayoutLib.YAxisLib.Title { Text = $"y{i}" }, ShowSpikes = true })
            .ToList(),
        Shapes = Enumerable.Range(0, 4)
            .Select(i => new Shape { Type = Plotly.Blazor.LayoutLib.ShapeLib.TypeEnum.Line, X0 = i, X1 = i, Y0 = 0, Y1 = 1 })
            .ToList()
    };

    /// <summary>Scope chart redraw, user triggered.</summary>
    [Benchmark(Description = "Scope React: 14 traces x 1000 points")]
    public int ScopeReact()
    {
        object[] arguments =
        [
            scopeTraces.Select(trace => trace.PrepareJsInterop(PlotlyJsInterop.SerializerOptions)).ToList(),
            scopeLayout.PrepareJsInterop(PlotlyJsInterop.SerializerOptions),
            null,
            null
        ];

        return JsonSerializer.SerializeToUtf8Bytes(arguments, JsRuntimeOptions).Length;
    }

    /// <summary>Cursor relayout on hover, throttled to 50 ms.</summary>
    [Benchmark(Description = "Scope cursor Relayout: 4 shapes, 20 Hz")]
    public int ScopeCursorRelayout()
    {
        var prepared = cursorRelayout.PrepareJsInterop(PlotlyJsInterop.SerializerOptions);

        return JsonSerializer.SerializeToUtf8Bytes(prepared, JsRuntimeOptions).Length;
    }

    /// <summary>Restyle carrying a full channel.</summary>
    [Benchmark(Description = "Core UI Restyle: 1 trace x 10000 points")]
    public int CoreUiRestyle()
    {
        var prepared = restyleTrace.PrepareJsInterop(PlotlyJsInterop.SerializerOptions);

        return JsonSerializer.SerializeToUtf8Bytes(prepared, JsRuntimeOptions).Length;
    }

    /// <summary>
    ///     The product's own react: one pass with its own options, bypassing PrepareJsInterop. Only
    ///     PlotlyConverter improvements can reach this.
    /// </summary>
    [Benchmark(Description = "Core UI own ReactWithButtons: 5 traces x 10000 points")]
    public int CoreUiOwnReact() => JsonSerializer.SerializeToUtf8Bytes(ownReactPayload, ProductOptions).Length;
}
