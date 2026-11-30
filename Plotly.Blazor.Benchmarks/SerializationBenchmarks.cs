using System;
using System.Collections.Generic;
using System.Linq;
using System.Text.Json;
using BenchmarkDotNet.Attributes;
using Plotly.Blazor.LayoutLib;
using Plotly.Blazor.Traces;
using Plotly.Blazor.Traces.ScatterLib;

namespace Plotly.Blazor.Benchmarks;

/// <summary>
///     Measures the serialization path that every <c>React</c> / <c>NewPlot</c> call goes through.
/// </summary>
/// <remarks>
///     <para>
///         Three payload shapes, because they stress different parts of the pipeline:
///     </para>
///     <list type="bullet">
///         <item>
///             <c>PointHeavy</c> - one trace with many points. Dominated by per-value work
///             (boxing, number formatting).
///         </item>
///         <item>
///             <c>ObjectHeavy</c> - the same number of points spread over many traces. Dominated by
///             per-object reflection in <see cref="PlotlyConverter"/>, which walks every declared
///             property of every object regardless of how few are set.
///         </item>
///         <item>
///             <c>LayoutOnly</c> - no data at all. Isolates the object-graph cost.
///         </item>
///     </list>
///     <para>
///         <c>CurrentPipeline</c> is the baseline to beat: it reproduces both serialization passes that
///         happen today. <c>SinglePassReference</c> uses nothing but existing library options and exists
///         to show how much of the baseline is the double pass rather than the serializer itself.
///     </para>
/// </remarks>
[MemoryDiagnoser]
[MarkdownExporter]
public class SerializationBenchmarks
{
    /// <summary>Blazor serializes interop arguments with <see cref="JsonSerializerDefaults.Web"/>.</summary>
    private static readonly JsonSerializerOptions JsRuntimeOptions = new(JsonSerializerDefaults.Web);

    private IList<ITrace> data;
    private Layout layout;

    public enum Payload
    {
        PointHeavy100K,
        PointHeavy1M,
        ObjectHeavy400Traces,
        LayoutOnly
    }

    [ParamsSource(nameof(SelectedPayloads))]
    public Payload Shape { get; set; }

    /// <summary>
    ///     Reported as a column so the results table states which compile-time optimization steps produced
    ///     it. BenchmarkDotNet builds and runs a child process, so this is read there, not in the host -
    ///     without it, a sweep over the levels cannot prove that it measured different code.
    /// </summary>
    [ParamsSource(nameof(OptimizationSteps))]
    public string Optimizations { get; set; }

    public static IEnumerable<string> OptimizationSteps => [ActiveOptimizations.Describe()];

    /// <summary>
    ///     All payloads by default. The level sweep narrows this down via <c>PLOTLY_BENCH_PAYLOADS</c>,
    ///     because running <see cref="Payload.PointHeavy1M"/> six times over costs more wall clock than
    ///     it adds insight.
    /// </summary>
    public static IEnumerable<Payload> SelectedPayloads
    {
        get
        {
            var requested = Environment.GetEnvironmentVariable("PLOTLY_BENCH_PAYLOADS");
            if (string.IsNullOrWhiteSpace(requested))
            {
                return Enum.GetValues<Payload>();
            }

            return requested
                .Split(',', StringSplitOptions.RemoveEmptyEntries | StringSplitOptions.TrimEntries)
                .Select(Enum.Parse<Payload>)
                .ToList();
        }
    }

    [GlobalSetup]
    public void Setup()
    {
        switch (Shape)
        {
            case Payload.PointHeavy100K:
                data = [Trace(100_000, seed: 42)];
                layout = SmallLayout();
                break;
            case Payload.PointHeavy1M:
                data = [Trace(1_000_000, seed: 42)];
                layout = SmallLayout();
                break;
            case Payload.ObjectHeavy400Traces:
                data = Enumerable.Range(0, 400).Select(i => Trace(250, seed: i)).ToList();
                layout = SmallLayout();
                break;
            case Payload.LayoutOnly:
                data = null;
                layout = BigLayout();
                break;
            default:
                throw new ArgumentOutOfRangeException(nameof(Shape));
        }
    }

    private static ITrace Trace(int pointCount, int seed)
    {
        var random = new Random(seed);
        var x = new List<object>(pointCount);
        var y = new List<object>(pointCount);
        for (var i = 0; i < pointCount; i++)
        {
            x.Add(i * 0.001);
            y.Add(Math.Sin(i * 0.01) + random.NextDouble() * 0.1);
        }

        return new Scatter
        {
            Name = $"series-{seed}",
            Mode = ModeFlag.Lines | ModeFlag.Markers,
            X = x,
            Y = y,
            ShowLegend = true,
            Opacity = 0.9m,
            Marker = new Marker { Color = "#1f77b4", Size = 4m },
            Line = new Line { Color = "#1f77b4", Width = 1.5m }
        };
    }

    private static Layout SmallLayout() => new() { Title = new Title { Text = "benchmark" } };

    private static Layout BigLayout() => new()
    {
        Title = new Title { Text = "benchmark" },
        XAxis = Enumerable.Range(0, 8).Select(i => new XAxis { Title = new Plotly.Blazor.LayoutLib.XAxisLib.Title { Text = $"x{i}" } }).ToList(),
        YAxis = Enumerable.Range(0, 8).Select(i => new YAxis { Title = new Plotly.Blazor.LayoutLib.YAxisLib.Title { Text = $"y{i}" } }).ToList(),
        Shapes = Enumerable.Range(0, 100).Select(i => new Shape { X0 = i, X1 = i + 1, Y0 = 0, Y1 = 1 }).ToList(),
        Annotations = Enumerable.Range(0, 100).Select(i => new Annotation { Text = $"note-{i}", X = i, Y = 1 }).ToList()
    };

    /// <summary>
    ///     What ships today: <c>PrepareJsInterop</c> builds an ExpandoObject tree, then Blazor serializes
    ///     that tree a second time.
    /// </summary>
    [Benchmark(Baseline = true, Description = "current pipeline (PrepareJsInterop + JSRuntime)")]
    public int CurrentPipeline()
    {
        object[] arguments =
        [
            data?.Select(trace => trace?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions)).ToList(),
            layout?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions),
            null,
            null
        ];

        return JsonSerializer.SerializeToUtf8Bytes(arguments, JsRuntimeOptions).Length;
    }

    /// <summary>
    ///     The first pass only, to show how the baseline splits between building the tree and serializing it.
    /// </summary>
    [Benchmark(Description = "PrepareJsInterop only")]
    public int PrepareOnly()
    {
        var prepared = data?.Select(trace => trace?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions)).ToList();
        var preparedLayout = layout?.PrepareJsInterop(PlotlyJsInterop.SerializerOptions);

        return (prepared?.Count ?? 0) + (preparedLayout is null ? 0 : 1);
    }

    /// <summary>
    ///     One pass with the library's existing options. No new serialization code - this is the reference
    ///     point that later work is measured against.
    /// </summary>
    [Benchmark(Description = "single pass, existing library options")]
    public int SinglePassReference()
    {
        object[] arguments = [data, layout, null, null];

        return JsonSerializer.SerializeToUtf8Bytes(arguments, PlotlyJsInterop.SerializerOptions).Length;
    }
}
