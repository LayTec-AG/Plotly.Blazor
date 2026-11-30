using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Plotly.Blazor.LayoutLib;
using Plotly.Blazor.Traces;
using Plotly.Blazor.Traces.ScatterLib;
using Plotly.Blazor.Traces.ScatterLib.LineLib;
using Plotly.Blazor.Traces.ScatterLib.MarkerLib;

namespace Plotly.Blazor.Tests.Golden;

/// <summary>
///     The catalogue of payloads whose wire format is pinned down by <see cref="GoldenSerializationTests"/>.
///     Every case has to be deterministic: no randomness, no <see cref="DateTime.Now"/>, no culture-dependent
///     formatting.
/// </summary>
internal static class GoldenCases
{
    private static List<object> Numbers(int count, double factor = 1.0) =>
        Enumerable.Range(0, count).Select(i => (object)(i * factor)).ToList();

    public static IEnumerable<TestCaseData> All()
    {
        // ---- Scatter: the shapes users hit most -------------------------------------------------
        yield return Case("scatter-minimal", new Scatter
        {
            X = [1, 2, 3],
            Y = [4, 5, 6]
        });

        yield return Case("scatter-full", new Scatter
        {
            Name = "series one",
            Mode = ModeFlag.Lines | ModeFlag.Markers,
            X = [1, 2, 3],
            Y = [1.5, 2.5, 3.5],
            TextArray = ["a", "b", "c"],
            HoverTemplate = "%{x}: %{y}",
            LegendGroup = "group-1",
            ShowLegend = true,
            Opacity = 0.9m,
            Marker = new Marker { Color = "#1f77b4", Size = 4m, Symbol = SymbolEnum.Circle },
            Line = new Plotly.Blazor.Traces.ScatterLib.Line { Color = "#1f77b4", Width = 1.5m, Shape = ShapeEnum.Linear }
        });

        // ---- Flag enums via EnumConverter -------------------------------------------------------
        yield return Case("enum-flag-combined", new Scatter { Mode = ModeFlag.Lines | ModeFlag.Markers | ModeFlag.Text });
        yield return Case("enum-flag-single", new Scatter { Mode = ModeFlag.Text });
        yield return Case("enum-flag-none", new Scatter { Mode = ModeFlag.None });

        // ---- Array edges around the future bdata threshold (64) --------------------------------
        yield return Case("array-empty", new Scatter { X = [], Y = [] });
        yield return Case("array-single-element", new Scatter { X = [1], Y = [2] });
        yield return Case("array-63-elements", new Scatter { X = Numbers(63, 0.001), Y = Numbers(63, 0.5) });
        yield return Case("array-64-elements", new Scatter { X = Numbers(64, 0.001), Y = Numbers(64, 0.5) });
        yield return Case("array-65-elements", new Scatter { X = Numbers(65, 0.001), Y = Numbers(65, 0.5) });

        // ---- Content that must never end up in a typed array ------------------------------------
        yield return Case("array-null-gap", new Scatter
        {
            X = [1, 2, 3, 4],
            Y = [1, null, 3, null]
        });

        yield return Case("array-mixed-types", new Scatter
        {
            X = [1, "two", 2.5, true, null],
            Y = [1, 2, 3, 4, 5]
        });

        yield return Case("array-categorical-strings", new Scatter
        {
            X = ["alpha", "beta", "gamma"],
            Y = [1, 2, 3]
        });

        yield return Case("array-nested-lists", new HeatMap
        {
            Z =
            [
                new List<object> { 1, 2, 3 },
                new List<object> { 4, 5, 6 }
            ]
        });

        // ---- Numeric boundaries -----------------------------------------------------------------
        yield return Case("numbers-long-boundary", new Scatter
        {
            // +-2^53 is the point where double loses integer precision; relevant for any binary encoding.
            X = [9007199254740992L, -9007199254740992L, 9007199254740993L],
            Y = [1, 2, 3]
        });

        yield return Case("numbers-integral-types", new Scatter
        {
            X = [(short)1, 2, 3L, (byte)4, (sbyte)-5, (uint)6, (ushort)7],
            Y = [1, 2, 3, 4, 5, 6, 7]
        });

        yield return Case("numbers-float-and-decimal", new Scatter
        {
            X = [1.5f, 2.5d, 3.5m],
            Y = [1, 2, 3]
        });

        yield return Case("numbers-small-and-large", new Scatter
        {
            X = [1e-7, 1e17, -0.0, 0.1 + 0.2],
            Y = [1, 2, 3, 4]
        });

        // ---- Date axes: DateTimeConverter switches format depending on the time component -------
        yield return Case("datetime-date-only", new Scatter
        {
            X = [new DateTime(2026, 8, 18), new DateTime(2026, 8, 19)],
            Y = [1, 2]
        });

        yield return Case("datetime-with-time", new Scatter
        {
            X = [new DateTime(2026, 8, 18, 13, 45, 30), new DateTime(2026, 8, 18, 13, 45, 31)],
            Y = [1, 2]
        });

        yield return Case("datetimeoffset", new Scatter
        {
            X = [new DateTimeOffset(2026, 8, 18, 13, 45, 30, TimeSpan.FromHours(2))],
            Y = [1]
        });

        // ---- One case per trace family: the generated shapes differ enough to matter ------------
        yield return Case("trace-scattergl", new ScatterGl { X = [1, 2, 3], Y = [1, 4, 9], Mode = Plotly.Blazor.Traces.ScatterGlLib.ModeFlag.Markers });
        yield return Case("trace-bar", new Bar { X = ["a", "b"], Y = [3, 7] });
        yield return Case("trace-heatmap", new HeatMap { X = [1, 2], Y = [1, 2], Z = [new List<object> { 1, 2 }, new List<object> { 3, 4 }] });
        yield return Case("trace-surface", new Surface { Z = [new List<object> { 1, 2 }, new List<object> { 3, 4 }] });
        yield return Case("trace-scatter3d", new Scatter3D { X = [1, 2], Y = [3, 4], Z = [5, 6] });
        yield return Case("trace-pie", new Pie { Labels = ["a", "b"], Values = [30, 70] });
        yield return Case("trace-box", new Box { Y = [1, 2, 3, 4, 5] });
        yield return Case("trace-candlestick", new Candlestick
        {
            X = [new DateTime(2026, 8, 18)],
            Open = [10],
            High = [12],
            Low = [9],
            Close = [11]
        });

        yield return Case("traces-multiple-polymorphic", [
            new Scatter { X = [1, 2], Y = [3, 4] },
            new Bar { X = [1, 2], Y = [5, 6] }
        ]);

        // ---- Layout ------------------------------------------------------------------------------
        yield return LayoutCase("layout-minimal", new Layout { Title = new Title { Text = "chart" } });

        yield return LayoutCase("layout-subplot-axes", new Layout
        {
            // [Subplot] on IList<XAxis> serializes as xaxis, xaxis2, xaxis3, ...
            XAxis = [new XAxis { Title = new Plotly.Blazor.LayoutLib.XAxisLib.Title { Text = "first" } }, new XAxis { Title = new Plotly.Blazor.LayoutLib.XAxisLib.Title { Text = "second" } }],
            YAxis = [new YAxis { Title = new Plotly.Blazor.LayoutLib.YAxisLib.Title { Text = "left" } }]
        });

        yield return LayoutCase("layout-array-attribute", new Layout
        {
            // [Array] counterpart of Meta
            MetaArray = ["one", "two"]
        });

        yield return LayoutCase("layout-array-standalone-wins", new Layout
        {
            // Both set: PlotlyConverter must emit only the standalone value.
            Meta = "single",
            MetaArray = ["one", "two"]
        });

        yield return LayoutCase("layout-shapes-and-annotations", new Layout
        {
            Shapes = [new Shape { X0 = 1, X1 = 2, Y0 = 3, Y1 = 4, FillColor = "#ff0000" }],
            Annotations = [new Annotation { Text = "note", X = 1, Y = 2 }]
        });

        // ---- Config ------------------------------------------------------------------------------
        yield return new TestCaseData("config-basic", WireFormat.ReactArguments(
            null,
            null,
            new Config { Responsive = true, DisplayLogo = false, DoubleClickDelay = 300m, Locale = "de" },
            null)).SetName("config-basic");

        // ---- Frames ------------------------------------------------------------------------------
        yield return new TestCaseData("frames-basic", WireFormat.ReactArguments(
            null,
            null,
            null,
            [
                new Frames { Name = "f1", Data = new Scatter { X = [1, 2], Y = [3, 4] } },
                new Frames { Name = "f2", Data = new Scatter { X = [2, 3], Y = [4, 5] } }
            ])).SetName("frames-basic");

        // ---- Everything at once: the payload a real React() sends --------------------------------
        yield return new TestCaseData("chart-complete", WireFormat.ReactArguments(
            [
                new Scatter { Name = "s", Mode = ModeFlag.Lines, X = [1, 2, 3], Y = [1, 4, 9] },
                new Bar { Name = "b", X = ["a", "b"], Y = [3, 7] }
            ],
            new Layout
            {
                Title = new Title { Text = "complete" },
                XAxis = [new XAxis { Title = new Plotly.Blazor.LayoutLib.XAxisLib.Title { Text = "x" } }],
                Shapes = [new Shape { X0 = 0, X1 = 1, Y0 = 0, Y1 = 1 }]
            },
            new Config { Responsive = true },
            [new Frames { Name = "f1", Data = new Scatter { X = [1], Y = [2] } }])).SetName("chart-complete");
    }

    private static TestCaseData Case(string name, ITrace trace) => Case(name, [trace]);

    private static TestCaseData Case(string name, IList<ITrace> traces) =>
        new TestCaseData(name, WireFormat.ReactArguments(traces, null, null, null)).SetName(name);

    private static TestCaseData LayoutCase(string name, Layout layout) =>
        new TestCaseData(name, WireFormat.ReactArguments(null, layout, null, null)).SetName(name);
}
