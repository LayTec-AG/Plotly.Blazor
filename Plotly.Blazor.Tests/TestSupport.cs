using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Text.Json;
using System.Threading;
using System.Threading.Tasks;
using Microsoft.AspNetCore.Components;
using Microsoft.AspNetCore.Components.RenderTree;
using Microsoft.Extensions.Logging.Abstractions;
using Microsoft.JSInterop;

namespace Plotly.Blazor.Tests;

/// <summary>One call into the interop module: the identifier, the raw args and each arg as the JSON the browser gets.</summary>
internal sealed record JsCall(string Identifier, object[] Args, string[] Json)
{
    /// <summary>JSON of the argument after the chart id / dotnet reference, i.e. what plotly.js receives.</summary>
    public string Arg(int index) => Json[index];

    public JsonElement Parse(int index) => JsonDocument.Parse(Json[index]).RootElement;
}

/// <summary>Stands in for the imported plotly-interop module and records every call except the script import.</summary>
internal sealed class RecordingModule : IJSObjectReference
{
    private static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web);

    public List<JsCall> Calls { get; } = [];

    public object Result { get; set; }

    /// <summary>Awaited inside every recorded call; lets a test hold a call open.</summary>
    public Func<string, Task> Gate { get; set; }

    public bool Disposed { get; private set; }

    public bool ThrowOnDispose { get; init; }

    public JsCall Single(string identifier) => Calls.Single(c => c.Identifier == identifier);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object[] args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public async ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object[] args)
    {
        if (identifier == "importScript")
        {
            return default;
        }

        // serialized now: the payload is a lazy Select over Data, which the test may change afterwards
        Calls.Add(new(identifier, args, args.Select(a => a is DotNetObjectReference<PlotlyChart> ? "dotnet" : JsonSerializer.Serialize(a, Web)).ToArray()));
        if (Gate != null)
        {
            await Gate(identifier);
        }

        return Result is TValue value ? value : default;
    }

    public ValueTask DisposeAsync()
    {
        Disposed = true;
        return ThrowOnDispose ? throw new InvalidOperationException("dispose failed") : ValueTask.CompletedTask;
    }
}

internal sealed class RecordingRuntime(RecordingModule module) : IJSRuntime
{
    public int ImportCount { get; private set; }

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, object[] args) => InvokeAsync<TValue>(identifier, CancellationToken.None, args);

    public ValueTask<TValue> InvokeAsync<TValue>(string identifier, CancellationToken cancellationToken, object[] args)
    {
        ImportCount++;
        return new((TValue)(object)module);
    }
}

internal static class TestChart
{
    /// <summary>A chart wired to a recording module, as Blazor would leave it after OnInitialized.</summary>
    public static (PlotlyChart Chart, RecordingModule Js) Create(params ITrace[] traces)
    {
        var module = new RecordingModule();
        var chart = new PlotlyChart { Id = "chart", Data = traces.ToList(), Layout = new Layout(), Config = new Config(), Frames = [] };
        typeof(PlotlyChart).GetProperty("JsRuntime", BindingFlags.Instance | BindingFlags.NonPublic)!.SetValue(chart, new RecordingRuntime(module));
        typeof(PlotlyChart).GetMethod("OnInitialized", BindingFlags.Instance | BindingFlags.NonPublic)!.Invoke(chart, null);
        return (chart, module);
    }

    public static PlotlyJsInterop Interop(PlotlyChart chart) =>
        (PlotlyJsInterop)typeof(PlotlyChart).GetProperty("Interop", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(chart);

    public static EventCallback<T> Callback<T>(Action<T> action) => new(null, action);
}

/// <summary>The smallest renderer that runs a component's real lifecycle: parameters, render, OnAfterRender.</summary>
internal sealed class TestRenderer(IJSRuntime jsRuntime) : Renderer(new Services(jsRuntime), NullLoggerFactory.Instance)
{
    public override Dispatcher Dispatcher { get; } = Dispatcher.CreateDefault();

    public Exception Error { get; private set; }

    private readonly Host host = new();
    private PlotlyChart chart;

    /// <summary>Renders a PlotlyChart as the child of a parent, as in an app, or re-renders the parent with new chart parameters.</summary>
    public Task<PlotlyChart> RenderChart(Dictionary<string, object> parameters) => Dispatcher.InvokeAsync(async () =>
    {
        RenderFragment content = builder =>
        {
            builder.OpenComponent<PlotlyChart>(0);
            foreach (var (name, value) in parameters)
            {
                builder.AddComponentParameter(1, name, value);
            }

            builder.AddComponentReferenceCapture(2, reference => chart = (PlotlyChart)reference);
            builder.CloseComponent();
        };

        if (hostId == null)
        {
            hostId = AssignRootComponentId(host);
            await RenderRootComponentAsync(hostId.Value, ParameterView.FromDictionary(new Dictionary<string, object> { [nameof(Host.Content)] = content }));
        }
        else
        {
            await host.SetParametersAsync(ParameterView.FromDictionary(new Dictionary<string, object> { [nameof(Host.Content)] = content }));
        }

        return chart;
    });

    private int? hostId;

    protected override void HandleException(Exception exception) => Error = exception;

    protected override Task UpdateDisplayAsync(in RenderBatch renderBatch) => Task.CompletedTask;

    private sealed class Host : ComponentBase
    {
        [Parameter] public RenderFragment Content { get; set; }

        protected override void BuildRenderTree(Microsoft.AspNetCore.Components.Rendering.RenderTreeBuilder builder) => builder.AddContent(0, Content);
    }

    private sealed class Services(IJSRuntime jsRuntime) : IServiceProvider
    {
        public object GetService(Type serviceType) => serviceType == typeof(IJSRuntime) ? jsRuntime : null;
    }
}
