using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using System.Threading.Tasks;
using AwesomeAssertions;
using Microsoft.JSInterop;
using NUnit.Framework;
using Plotly.Blazor.Traces;

namespace Plotly.Blazor.Tests;

/// <summary>Trace and frame calls keep PlotlyChart.Data/Frames in the order plotly.js ends up with, and send the same call to the browser.</summary>
public class ChartApiTests
{
    private static readonly Scatter A = new() { Name = "a" }, B = new() { Name = "b" }, C = new() { Name = "c" }, X = new() { Name = "x" }, Y = new() { Name = "y" };

    [TestCase(new[] { 0 }, null, "b c a")]
    [TestCase(new[] { 2 }, new[] { 0 }, "c a b")]
    [TestCase(new[] { -1 }, new[] { 0 }, "c a b")]
    [TestCase(new[] { 0, 1 }, new[] { 2, 0 }, "b c a")]
    public void TraceOrder_FollowsPlotlyMoveTraces(int[] current, int[] target, string expected)
    {
        var items = new List<string> { "a", "b", "c" };
        TraceOrder.Move(items, current, target);
        string.Join(" ", items).Should().Be(expected);
    }

    [Test]
    public async Task DeleteTrace_WithMinusOne_RemovesTheLastTrace()
    {
        var (chart, js) = Chart(A, B, C);
        await chart.DeleteTrace(-1);
        Names(chart).Should().Be("a b");
        js.Calls.Single().Should().Be("deleteTrace 2");
    }

    [Test]
    public async Task AddTrace_WithMinusOne_InsertsBeforeTheLastTrace()
    {
        var (chart, _) = Chart(A, B, C);
        await chart.AddTrace(X, -1);
        Names(chart).Should().Be("a b x c");
    }

    [Test]
    public async Task AddTraces_PutsEachTraceAtItsIndex()
    {
        var (chart, js) = Chart(A, B);
        await chart.AddTraces([X, Y], [0, -1]);
        Names(chart).Should().Be("x a b y");
        js.Calls.Single().Should().Be("addTraces 2 0,-1");
    }

    [Test]
    public async Task DeleteTraces_RemovesAllGivenTraces()
    {
        var (chart, js) = Chart(A, B, C);
        await chart.DeleteTraces([0, -1]);
        Names(chart).Should().Be("b");
        js.Calls.Single().Should().Be("deleteTraces 2,0");
    }

    // plotly.js rejects such a call as a whole; Data must stay as the browser keeps it
    [TestCase(new[] { 0, 7 })]
    [TestCase(new[] { 0, -3 })]
    public async Task DeleteTraces_WithAnUnknownOrRepeatedIndex_ThrowsAndChangesNothing(int[] indices)
    {
        var (chart, js) = Chart(A, B, C);
        await FluentActions.Awaiting(() => chart.DeleteTraces(indices)).Should().ThrowAsync<ArgumentException>();
        Names(chart).Should().Be("a b c");
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task MoveTraces_WithARepeatedIndex_ThrowsAndChangesNothing()
    {
        var (chart, js) = Chart(A, B, C);
        await FluentActions.Awaiting(() => chart.MoveTraces([0, -3], [0, 1])).Should().ThrowAsync<ArgumentException>();
        await FluentActions.Awaiting(() => chart.MoveTraces([0, 1], [2, -1])).Should().ThrowAsync<ArgumentException>();
        Names(chart).Should().Be("a b c");
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task AddTraces_WithAnIndexOutOfRangeOrANullTrace_ThrowsAndAddsNothing()
    {
        var (chart, js) = Chart(A, B);
        await FluentActions.Awaiting(() => chart.AddTraces([X], [99])).Should().ThrowAsync<ArgumentOutOfRangeException>();
        await FluentActions.Awaiting(() => chart.AddTraces([X, null])).Should().ThrowAsync<ArgumentException>();
        Names(chart).Should().Be("a b");
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task ACanceledCall_LeavesDataUnchanged()
    {
        var (chart, js) = Chart(A, B, C);
        await FluentActions.Awaiting(() => chart.MoveTraces([0], cancellationToken: new CancellationToken(true))).Should().ThrowAsync<OperationCanceledException>();
        Names(chart).Should().Be("a b c");
        js.Calls.Should().BeEmpty();
    }

    [Test]
    public async Task MoveTraces_WithoutTargets_MovesToTheEnd()
    {
        var (chart, js) = Chart(A, B, C);
        await chart.MoveTraces([0]);
        Names(chart).Should().Be("b c a");
        js.Calls.Single().Should().Be("moveTraces 0 -");
    }

    [Test]
    public async Task AddFrames_ReplacesAFrameOfTheSameName_AndAnimateSendsTheNames()
    {
        var (chart, js) = Chart();
        chart.Frames = [new Frames { Name = "one", Group = "old" }];
        await chart.AddFrames([new Frames { Name = "one", Group = "new" }, new Frames { Name = "two" }]);
        chart.Frames.Select(f => f.Name + ":" + f.Group).Should().Equal("one:new", "two:");

        await chart.Animate(["two"]);
        await chart.Animate("group");
        js.Calls.Should().Equal("addFrames", "animate two -", "animate group -");
    }

    [Test]
    public async Task AddFrames_KeepsTwoNewFramesOfTheSameName_AsPlotlyDoes()
    {
        var (chart, _) = Chart();
        await chart.AddFrames([new Frames { Name = "intro" }, new Frames { Name = "intro" }, new Frames(), new Frames()]);
        chart.Frames.Should().HaveCount(4);
    }

    private static string Names(PlotlyChart chart) => string.Join(" ", chart.Data.Cast<Scatter>().Select(t => t.Name));

    private static (PlotlyChart, RecordingModule) Chart(params ITrace[] traces)
    {
        var module = new RecordingModule();
        var chart = new PlotlyChart { Data = traces.ToList() };
        typeof(PlotlyChart).GetProperty("JsRuntime", BindingFlags.Instance | BindingFlags.NonPublic | BindingFlags.Public)!.SetValue(chart, new Runtime(module));
        typeof(PlotlyChart).GetMethod("OnInitialized", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(chart, null);
        return (chart, module);
    }

    private sealed class Runtime(IJSObjectReference module) : IJSRuntime
    {
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object[] args) => new((TValue)module);
        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object[] args) => new((TValue)module);
    }

    private sealed class RecordingModule : IJSObjectReference
    {
        public List<string> Calls { get; } = [];

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object[] args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

        public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object[] args)
        {
            if (identifier == "importScript") return new(default(TValue));
            // args[0] is the chart id; the rest is what plotly.js gets
            Calls.Add(string.Join(" ", new[] { identifier }.Concat(args.Skip(1).Select(Describe)).Where(s => s.Length > 0)));
            return new(default(TValue));
        }

        private static string Describe(object arg) => arg switch
        {
            null => "-",
            string s => s,
            IEnumerable<int> ints => string.Join(",", ints),
            IEnumerable<string> names => string.Join(",", names),
            IEnumerable<object> items => items.Count().ToString(),
            int i => i.ToString(),
            _ => ""
        };

        public ValueTask DisposeAsync() => ValueTask.CompletedTask;
    }
}
