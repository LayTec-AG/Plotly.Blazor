using System;
using BenchmarkDotNet.Running;
using Plotly.Blazor;

namespace Plotly.Blazor.Benchmarks;

public static class Program
{
    public static void Main(string[] args)
    {
        // The host build's level. What actually gets measured is the level of the child process that
        // BenchmarkDotNet builds and runs, which is reported in the 'Optimizations' column of the results
        // table - see SerializationBenchmarks.Optimizations.
        Console.WriteLine($"Plotly.Blazor optimizations (host build): {ActiveOptimizations.Describe()}");

        BenchmarkSwitcher.FromAssembly(typeof(Program).Assembly).Run(args);
    }
}
