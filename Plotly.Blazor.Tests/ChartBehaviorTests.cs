using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Reflection;
using System.Text.RegularExpressions;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.JSInterop;
using NUnit.Framework;
using Plotly.Blazor.Interop;
using Plotly.Blazor.LayoutLib;
using Plotly.Blazor.Traces;

namespace Plotly.Blazor.Tests;

/// <summary>PlotlyChart keeps Data/Layout in step with the call it sends to the browser, and validates before it changes anything.</summary>
public class ChartBehaviorTests
{
    private static Scatter Line(string name, params object[] x) => new() { Name = name, X = x.ToList(), Y = x.ToList() };

    private static string AllJson(JsCall call) => string.Join(" ", call.Json);

    // ---- lifecycle through a real renderer ----------------------------------------------------

    [Test]
    public async Task FirstRender_FillsInMissingParameters_ReportsThem_AndDrawsBeforeAfterRender()
    {
        var module = new RecordingModule();
        var renderer = new TestRenderer(new RecordingRuntime(module));
        var reported = new List<string>();
        var chart = await renderer.RenderChart(new()
        {
            [nameof(PlotlyChart.IdChanged)] = TestChart.Callback<string>(id => reported.Add("id")),
            [nameof(PlotlyChart.DataChanged)] = TestChart.Callback<IList<ITrace>>(_ => reported.Add("data")),
            [nameof(PlotlyChart.LayoutChanged)] = TestChart.Callback<Layout>(_ => reported.Add("layout")),
            [nameof(PlotlyChart.ConfigChanged)] = TestChart.Callback<Config>(_ => reported.Add("config")),
            [nameof(PlotlyChart.FramesChanged)] = TestChart.Callback<IList<Frames>>(_ => reported.Add("frames")),
            [nameof(PlotlyChart.AfterRender)] = (Action)(() => reported.Add("after:" + module.Calls.Count))
        });

        renderer.Error.Should().BeNull();
        chart.Id.Should().StartWith("PlotlyChart");
        (chart.Data, chart.Layout, chart.Config, chart.Frames).Should().NotBe((null, null, null, null));
        reported.Should().Equal("id", "data", "layout", "config", "frames", "after:1");
        module.Calls.Single().Identifier.Should().Be("newPlot");
        module.Calls.Single().Args[0].Should().Be(chart.Id);
    }

    [Test]
    public async Task GivenParameters_AreKept_AndNotReportedAsChanged()
    {
        var module = new RecordingModule();
        var renderer = new TestRenderer(new RecordingRuntime(module));
        var data = new List<ITrace> { Line("a", 1) };
        var reported = 0;
        var chart = await renderer.RenderChart(new()
        {
            [nameof(PlotlyChart.Id)] = "mine",
            [nameof(PlotlyChart.Data)] = data,
            [nameof(PlotlyChart.IdChanged)] = TestChart.Callback<string>(_ => reported++),
            [nameof(PlotlyChart.DataChanged)] = TestChart.Callback<IList<ITrace>>(_ => reported++)
        });

        chart.Id.Should().Be("mine");
        chart.Data.Should().BeSameAs(data);
        reported.Should().Be(0);
        AllJson(module.Single("newPlot")).Should().Contain("\"name\":\"a\"");
    }

    [Test]
    public async Task ShowingAHiddenChart_Redraws_ButOtherParameterUpdatesDoNot()
    {
        var module = new RecordingModule();
        var renderer = new TestRenderer(new RecordingRuntime(module));
        await renderer.RenderChart(new() { [nameof(PlotlyChart.Id)] = "c", [nameof(PlotlyChart.Hidden)] = true });

        await renderer.RenderChart(new() { [nameof(PlotlyChart.Id)] = "c", [nameof(PlotlyChart.Hidden)] = true });
        module.Calls.Select(c => c.Identifier).Should().Equal("newPlot");

        await renderer.RenderChart(new() { [nameof(PlotlyChart.Id)] = "c", [nameof(PlotlyChart.Hidden)] = false });
        renderer.Error.Should().BeNull();
        module.Calls.Select(c => c.Identifier).Should().Equal("newPlot", "react");
    }

    // ---- whole-chart calls ---------------------------------------------------------------------

    [Test]
    public async Task React_SendsTheChartsCurrentDataLayoutAndConfig()
    {
        var (chart, js) = TestChart.Create(Line("a", 1, 2));
        chart.Layout.Width = 300;
        chart.Config.Responsive = true;

        await chart.React();
        await chart.NewPlot();

        foreach (var call in js.Calls)
        {
            call.Args[0].Should().Be("chart");
            AllJson(call).Should().Contain("\"name\":\"a\"").And.Contain("\"x\":[1,2]").And.Contain("\"width\":300").And.Contain("\"responsive\":true");
        }

        js.Calls.Select(c => c.Identifier).Should().Equal("react", "newPlot");
    }

    [Test]
    public async Task Relayout_WithoutArguments_SendsTheWholeLayout()
    {
        var (chart, js) = TestChart.Create();
        chart.Layout.Title = new Title { Text = "T" };

        await chart.Relayout();

        js.Single("relayout").Arg(1).Should().Contain("\"text\":\"T\"");
    }

    [Test]
    public async Task Relayout_WithPartialValue_UpdatesLayout_AndSendsOnlyThatValue()
    {
        var (chart, js) = TestChart.Create();
        chart.Layout.Height = 200;

        await chart.Relayout(new { width = 500 });

        chart.Layout.Width.Should().Be(500);
        chart.Layout.Height.Should().Be(200, "properties not in the update stay as they were");
        js.Single("relayout").Arg(1).Should().Be("{\"width\":500}");
    }

    [Test]
    public async Task Relayout_WithNull_IsANoOp()
    {
        var (chart, js) = TestChart.Create();
        await chart.Relayout<object>(null);
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task Relayout_WithNestedObject_UpdatesTheNestedLayoutObject()
    {
        var (chart, _) = TestChart.Create();
        chart.Layout.Title = new Title { Text = "old" };

        await chart.Relayout(new { title = new { text = "new" } });

        chart.Layout.Title.Text.Should().Be("new");
    }

    [Test]
    public async Task Restyle_WithAnEnumValue_UpdatesTheTrace()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));

        await chart.Restyle(new Scatter { Mode = Traces.ScatterLib.ModeFlag.Lines }, 0);

        ((Scatter)chart.Data[0]).Mode.Should().Be(Traces.ScatterLib.ModeFlag.Lines);
        js.Single("restyle").Arg(1).Should().Contain("\"mode\":\"lines\"");
    }

    [Test]
    public async Task Restyle_WithoutIndex_UpdatesEveryTrace()
    {
        var (chart, js) = TestChart.Create(Line("a", 1), Line("b", 2));

        await chart.Restyle(new Scatter { Opacity = 0.5m });

        chart.Data.Cast<Scatter>().Select(t => (t.Name, t.Opacity)).Should().Equal(("a", 0.5m), ("b", 0.5m));
        var call = js.Single("restyle");
        call.Arg(1).Should().Contain("\"opacity\":0.5");
        call.Arg(2).Should().Be("[0,1]");
    }

    [Test]
    public async Task Restyle_WithMinusOne_UpdatesTheLastTraceOnly()
    {
        var (chart, js) = TestChart.Create(Line("a", 1), Line("b", 2));

        await chart.Restyle(new Scatter { Name = "z" }, -1);

        chart.Data.Cast<Scatter>().Select(t => t.Name).Should().Equal("a", "z");
        js.Single("restyle").Arg(2).Should().Be("[1]");
    }

    [Test]
    public async Task Restyle_RejectsInvalidArguments_WithoutChangingOrSendingAnything()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));

        await FluentActions.Awaiting(() => chart.Restyle(new Scatter { Name = "z" }, Array.Empty<int>())).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => chart.Restyle(null, 0)).Should().ThrowAsync<ArgumentNullException>();
        await FluentActions.Awaiting(() => chart.Restyle(new Scatter { Name = "z" }, 1)).Should().ThrowAsync<ArgumentOutOfRangeException>();

        ((Scatter)chart.Data[0]).Name.Should().Be("a");
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task Update_SendsDataLayoutAndIndices()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));

        await chart.Update(new { opacity = 0.3 }, new { width = 10 }, [0]);
        await chart.Update();

        js.Calls[0].Json.Skip(1).Should().Equal("{\"opacity\":0.3}", "{\"width\":10}", "[0]");
        js.Calls[1].Json.Skip(1).Should().Equal("null", "null", "null");
    }

    [Test]
    public async Task Clear_EmptiesData_ReportsIt_AndRedraws()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));
        IList<ITrace> reported = null;
        chart.DataChanged = TestChart.Callback<IList<ITrace>>(d => reported = d);

        await chart.Clear();

        chart.Data.Should().BeEmpty();
        reported.Should().BeSameAs(chart.Data);
        AllJson(js.Single("react")).Should().NotContain("\"name\"");
    }

    [Test]
    public async Task Purge_ResetsDataLayoutConfigAndFrames_ReportsEach_AndPurgesThePlot()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));
        chart.Layout.Width = 1;
        chart.Frames.Add(new Frames { Name = "f" });
        var reported = new List<string>();
        chart.DataChanged = TestChart.Callback<IList<ITrace>>(_ => reported.Add("data"));
        chart.LayoutChanged = TestChart.Callback<Layout>(_ => reported.Add("layout"));
        chart.ConfigChanged = TestChart.Callback<Config>(_ => reported.Add("config"));
        chart.FramesChanged = TestChart.Callback<IList<Frames>>(_ => reported.Add("frames"));

        await chart.Purge();

        chart.Data.Should().BeEmpty();
        chart.Frames.Should().BeEmpty();
        chart.Layout.Width.Should().BeNull();
        reported.Should().Equal("data", "layout", "config", "frames");
        js.Single("purge").Args.Should().Equal("chart");
    }

    // ---- single traces --------------------------------------------------------------------------

    [Test]
    public async Task AddTrace_WithoutIndex_Appends_ReportsIt_AndSendsTheTrace()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));
        var reported = 0;
        chart.DataChanged = TestChart.Callback<IList<ITrace>>(_ => reported++);

        await chart.AddTrace(Line("b", 2));

        chart.Data.Cast<Scatter>().Select(t => t.Name).Should().Equal("a", "b");
        reported.Should().Be(1);
        var call = js.Single("addTrace");
        call.Arg(1).Should().Contain("\"name\":\"b\"").And.Contain("\"type\":\"scatter\"");
        call.Arg(2).Should().Be("null");
    }

    [Test]
    public async Task AddTrace_BeyondTheEnd_Throws_AndAddsNothing()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));

        await FluentActions.Awaiting(() => chart.AddTrace(Line("b", 2), 1)).Should().ThrowAsync<ArgumentOutOfRangeException>();

        chart.Data.Should().HaveCount(1);
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task DeleteTrace_ByReference_RemovesThatTrace_AndUnknownTracesAreIgnored()
    {
        var b = Line("b", 2);
        var (chart, js) = TestChart.Create(Line("a", 1), b);

        await chart.DeleteTrace(Line("unknown"));
        await chart.DeleteTrace(b);
        await chart.DeleteTrace(5);

        chart.Data.Cast<Scatter>().Select(t => t.Name).Should().Equal("a");
        js.Calls.Single().Json.Skip(1).Should().Equal("1");
        await FluentActions.Awaiting(() => chart.DeleteTrace((ITrace)null)).Should().ThrowAsync<ArgumentNullException>();
    }

    // ---- extend / prepend -------------------------------------------------------------------------

    [Test]
    public async Task ExtendTrace_AppendsLocally_AndSendsOneListPerTrace()
    {
        var (chart, js) = TestChart.Create(Line("a", 1), Line("b", 1));

        await chart.ExtendTrace(2, 20, -1);

        ((Scatter)chart.Data[1]).X.Should().Equal(1, 2);
        ((Scatter)chart.Data[1]).Y.Should().Equal(1, 20);
        ((Scatter)chart.Data[0]).X.Should().Equal(1);
        js.Single("extendTraces").Json.Skip(1).Should().Equal("[[2]]", "[[20]]", "[-1]", "null");
    }

    [Test]
    public async Task ExtendTrace_WithMax_KeepsTheNewestPoints_AndSendsMax()
    {
        var (chart, js) = TestChart.Create(Line("a", 1, 2, 3));

        await chart.ExtendTrace([4, 5], [40, 50], 0, max: 3);

        ((Scatter)chart.Data[0]).X.Should().Equal(3, 4, 5);
        ((Scatter)chart.Data[0]).Y.Should().Equal(3, 40, 50);
        js.Single("extendTraces").Arg(4).Should().Be("3");
    }

    [Test]
    public async Task ExtendTrace_WithOnlyOneAxis_LeavesTheOtherAlone_AndBothNullIsANoOp()
    {
        var (chart, js) = TestChart.Create(Line("a", 1));

        await chart.ExtendTrace(null, 2, 0);
        await chart.ExtendTrace(2, null, 0);
        await chart.ExtendTrace((object)null, null, 0);
        await chart.ExtendTrace(null, (IEnumerable<object>)null, 0);

        ((Scatter)chart.Data[0]).X.Should().Equal(1, 2);
        ((Scatter)chart.Data[0]).Y.Should().Equal(1, 2);
        js.Calls.Select(c => (c.Arg(1), c.Arg(2))).Should().Equal(("null", "[[2]]"), ("[[2]]", "null"));
    }

    [Test]
    public async Task PrependTrace_InsertsAtTheFront_AndMaxKeepsTheFirstPoints()
    {
        var (chart, js) = TestChart.Create(Line("a", 3, 4));

        await chart.PrependTrace([1, 2], [10, 20], 0, max: 3);
        await chart.PrependTrace(null, 0, 0);
        await chart.PrependTrace(0, null, 0);
        await chart.PrependTrace((object)null, null, 0);

        ((Scatter)chart.Data[0]).X.Should().Equal(0, 1, 2, 3);
        ((Scatter)chart.Data[0]).Y.Should().Equal(0, 10, 20, 3);
        js.Calls.Select(c => c.Identifier).Should().Equal("prependTraces", "prependTraces", "prependTraces");
        js.Calls[0].Json.Skip(1).Should().Equal("[[1,2]]", "[[10,20]]", "[0]", "3");
    }

    [Test]
    public async Task ExtendTrace3D_AppendsXYZ_AndSendsThemToExtendTraces3D()
    {
        var (chart, js) = TestChart.Create(new Scatter3D { X = [1], Y = [1], Z = [1] });

        await chart.ExtendTrace3D(2, 3, 4, 0);
        await chart.ExtendTrace3D(null, null, 5, 0, max: 2);
        await chart.ExtendTrace3D(null, null, null, 0);

        var trace = (Scatter3D)chart.Data[0];
        (trace.X, trace.Y, trace.Z).Should().BeEquivalentTo((new object[] { 1, 2 }, new object[] { 1, 3 }, new object[] { 4, 5 }));
        js.Calls.Select(c => c.Identifier).Should().Equal("extendTraces3D", "extendTraces3D");
        js.Calls[0].Json.Skip(1).Should().Equal("[[2]]", "[[3]]", "[[4]]", "[0]", "null");
        js.Calls[1].Json.Skip(1).Should().Equal("null", "null", "[[5]]", "[0]", "2");
    }

    [Test]
    public async Task PrependTrace3D_PrependsXYZ_AndSendsThemToPrependTraces3D()
    {
        var (chart, js) = TestChart.Create(new Scatter3D { X = [1], Y = [1], Z = [1] });

        await chart.PrependTrace3D(0, 0, 0, -1, max: 2);
        await chart.PrependTrace3D(null, null, null, 0);

        var trace = (Scatter3D)chart.Data[0];
        trace.Z.Should().Equal(0, 1);
        js.Single("prependTraces3D").Json.Skip(1).Should().Equal("[[0]]", "[[0]]", "[[0]]", "[-1]", "2");
    }

    [Test]
    public async Task ExtendAndPrepend_RejectMissingOrMismatchedIndices_BeforeChangingAnything()
    {
        var (chart, js) = TestChart.Create(new Scatter3D { X = [1], Y = [1], Z = [1] });
        object[][] one = [[2]], two = [[2], [3]];
        var calls = new Func<Task>[]
        {
            () => chart.ExtendTraces(one, one, null), () => chart.ExtendTraces(one, one, []),
            () => chart.ExtendTraces(two, null, [0]), () => chart.ExtendTraces(null, two, [0]),
            () => chart.PrependTraces(one, one, null), () => chart.PrependTraces(one, one, []),
            () => chart.PrependTraces(two, null, [0]), () => chart.PrependTraces(null, two, [0]),
            () => chart.ExtendTraces3D(one, one, one, null), () => chart.ExtendTraces3D(one, one, one, []),
            () => chart.ExtendTraces3D(two, null, null, [0]), () => chart.ExtendTraces3D(null, two, null, [0]), () => chart.ExtendTraces3D(null, null, two, [0]),
            () => chart.PrependTraces3D(one, one, one, null), () => chart.PrependTraces3D(one, one, one, []),
            () => chart.PrependTraces3D(two, null, null, [0]), () => chart.PrependTraces3D(null, two, null, [0]), () => chart.PrependTraces3D(null, null, two, [0])
        };

        foreach (var call in calls)
        {
            await FluentActions.Awaiting(call).Should().ThrowAsync<ArgumentException>();
        }

        ((Scatter3D)chart.Data[0]).X.Should().Equal(1);
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task Extend_OnATraceWithoutData_ExplainsThatTheListMustBeInitialised_AndEmptyInputChangesNothing()
    {
        var (chart, js) = TestChart.Create(new Scatter());

        await FluentActions.Awaiting(() => chart.ExtendTrace(1, 1, 0)).Should().ThrowAsync<InvalidOperationException>().WithMessage("*initialise the X list*");

        await chart.ExtendTrace(Array.Empty<object>(), Array.Empty<object>(), 0);
        ((Scatter)chart.Data[0]).X.Should().BeNull();
        js.Calls.Should().ContainSingle();
    }

    [Test]
    public async Task PrependTrace_KeepsTheOrderOfThePrependedPoints_ForAnyListType()
    {
        var (chart, _) = TestChart.Create(new Scatter { X = new System.Collections.ObjectModel.Collection<object> { 3 } });

        await chart.PrependTrace([1, 2], null, 0);

        ((Scatter)chart.Data[0]).X.Should().Equal(1, 2, 3);
    }

    // ---- frames, images ---------------------------------------------------------------------------

    [Test]
    public async Task Animate_SendsNamesAndAnimationSettings()
    {
        var (chart, js) = TestChart.Create();

        await chart.Animate(["a", "b"], new Animation { Direction = AnimationLib.DirectionEnum.Reverse });
        await chart.Animate();

        js.Calls[0].Json.Skip(1).Should().Equal("[\"a\",\"b\"]", "{\"direction\":\"reverse\"}");
        js.Calls[1].Json.Skip(1).Should().Equal("null", "null");
    }

    [Test]
    public async Task ToImage_AndDownloadImage_PassFormatAndSize_AndReturnTheImage()
    {
        var (chart, js) = TestChart.Create();
        js.Result = "data:image/png;base64,AAA";

        var image = await chart.ToImage(ImageFormat.Png, 100, 200);
        await chart.DownloadImage(ImageFormat.Jpg, 1, 2, "file");

        image.Should().Be("data:image/png;base64,AAA");
        js.Calls[0].Json.Should().Equal("\"chart\"", "\"png\"", "100", "200");
        js.Calls[1].Json.Should().Equal("\"chart\"", "\"jpg\"", "1", "2", "\"file\"");
    }

    [Test]
    public async Task ToImage_FromChartDefinition_SendsTheFigureWithPlotlysPropertyNames()
    {
        var (chart, js) = TestChart.Create();
        js.Result = "img";

        var image = await PlotlyChart.ToImage(TestChart.Interop(chart),
            new ChartDefinition { Data = [Line("a", 1)], Layout = new Layout { Width = 5 }, Config = new Config() }, ImageFormat.Jpeg, 3, 4);

        image.Should().Be("img");
        var call = js.Single("toImageFromChartData");
        var figure = call.Parse(0);
        figure.GetProperty("data")[0].GetProperty("name").GetString().Should().Be("a");
        figure.GetProperty("layout").GetProperty("width").GetInt32().Should().Be(5);
        call.Json.Skip(1).Should().Equal("\"jpeg\"", "3", "4");
    }

    // ---- events -------------------------------------------------------------------------------------

    [Test]
    public void EventsFromTheBrowser_ReachTheirActions_AndWithoutActionsAreIgnored()
    {
        var chart = new PlotlyChart();
        var points = new[] { new EventDataPoint { TraceIndex = 1 } };
        var received = new List<object>();

        foreach (var invoke in AllEvents(chart, points))
        {
            invoke();
        }

        chart.ClickAction = p => received.Add(("click", (object)p));
        chart.HoverAction = p => received.Add(("hover", (object)p));
        chart.UnhoverAction = p => received.Add(("unhover", (object)p));
        chart.SelectedAction = p => received.Add(("selected", (object)p));
        chart.DoubleClickAction = () => received.Add("doubleclick");
        chart.LegendClickAction = p => received.Add(p);
        chart.RelayoutAction = p => received.Add(p);
        chart.RestyleAction = p => received.Add(p);

        foreach (var invoke in AllEvents(chart, points))
        {
            invoke();
        }

        received.Should().HaveCount(8);
        received.Take(4).Should().Equal(("click", (object)points), ("hover", (object)points), ("unhover", (object)points), ("selected", (object)points));
        received.Skip(4).Select(r => r is string s ? s : r.GetType().Name).Should().Equal("doubleclick", nameof(LegendEventDataPoint), nameof(RelayoutEventData), nameof(RestyleEventData));
    }

    private static IEnumerable<Action> AllEvents(PlotlyChart chart, EventDataPoint[] points) =>
    [
        () => chart.ClickEvent(points), () => chart.HoverEvent(points), () => chart.UnhoverEvent(points), () => chart.SelectedEvent(points),
        chart.DoubleClickEvent, () => chart.LegendClickEvent(new LegendEventDataPoint()),
        () => chart.RelayoutEvent(new RelayoutEventData()), () => chart.RestyleEvent(new RestyleEventData())
    ];

    [Test]
    public async Task EverySubscribe_CallsAnExportOfTheInteropScript_WithTheChart_AndEveryEventItSendsIsInvokable()
    {
        var (chart, js) = TestChart.Create();

        await chart.SubscribeClickEvent();
        await chart.SubscribeHoverEvent();
        await chart.SubscribeUnhoverEvent();
        await chart.SubscribeSelectedEvent();
        await chart.SubscribeDoubleClickEvent();
        await chart.SubscribeLegendClickEvent();
        await chart.SubscribeRelayoutEvent();
        await chart.SubscribeRestyleEvent();

        var script = File.ReadAllText(InteropScript());
        foreach (var call in js.Calls)
        {
            ((DotNetObjectReference<PlotlyChart>)call.Args[0]).Value.Should().BeSameAs(chart);
            call.Args[1].Should().Be("chart");
            script.Should().Contain($"export function {call.Identifier}(");
        }

        js.Calls.Should().HaveCount(8);

        var invokable = typeof(PlotlyChart).GetMethods().Select(m => m.GetCustomAttribute<JSInvokableAttribute>()?.Identifier).Where(i => i != null).ToHashSet();
        var sent = Regex.Matches(script, @"invokeMethodAsync\('(\w+)'").Select(m => m.Groups[1].Value).ToList();
        sent.Should().NotBeEmpty().And.OnlyContain(name => invokable.Contains(name));
    }

    private static string InteropScript([System.Runtime.CompilerServices.CallerFilePath] string here = "") =>
        Directory.GetFiles(Path.Combine(Path.GetDirectoryName(here)!, "..", "Plotly.Blazor", "wwwroot"), "plotly-interop-*.js").Single();

    // ---- interop lifecycle ----------------------------------------------------------------------------

    [Test]
    public async Task ACallQueuedBehindARunningOne_IsDropped_WhenTheChartIsDisposedMeanwhile()
    {
        var (chart, js) = TestChart.Create();
        var release = new TaskCompletionSource();
        js.Gate = id => id == "react" ? release.Task : Task.CompletedTask;
        js.Result = "img";

        var running = chart.React();
        var queued = chart.Relayout();
        var queuedImage = chart.ToImage(ImageFormat.Png, 1, 1);
        var disposing = chart.DisposeAsync().AsTask();
        release.SetResult();
        await Task.WhenAll(running, queued, queuedImage, disposing);

        (await queuedImage).Should().BeNull();
        js.Calls.Select(c => c.Identifier).Should().Equal("react", "purge");
        js.Disposed.Should().BeTrue();
    }

    [Test]
    public async Task Dispose_Twice_PurgesOnce_AndAFailingModuleDisposeIsSwallowed()
    {
        var module = new RecordingModule { ThrowOnDispose = true };
        var interop = new PlotlyJsInterop(new RecordingRuntime(module), new PlotlyChart { Id = "c" }, false);

        await interop.React(CancellationToken.None);
        await interop.DisposeAsync();
        interop.Dispose();

        module.Calls.Select(c => c.Identifier).Should().Equal("react", "purge");
    }

    [Test]
    public async Task ACancelledCall_WaitingForTheChart_IsNotSent()
    {
        var (chart, js) = TestChart.Create();
        var release = new TaskCompletionSource();
        js.Gate = _ => release.Task;
        var running = chart.React();

        using var cancel = new CancellationTokenSource();
        var waiting = chart.Relayout(cancel.Token);
        cancel.Cancel();

        await FluentActions.Awaiting(() => waiting).Should().ThrowAsync<OperationCanceledException>();
        release.SetResult();
        await running;
        js.Calls.Select(c => c.Identifier).Should().Equal("react");
    }

    [Test]
    public void Dispose_OfAChartThatWasNeverInitialized_DoesNothing()
    {
        FluentActions.Invoking(() => new PlotlyChart().Dispose()).Should().NotThrow();
    }
}
