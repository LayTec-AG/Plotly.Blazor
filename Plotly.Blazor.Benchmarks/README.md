# Plotly.Blazor.Benchmarks

Baseline measurements for the serialization path that every `React` / `NewPlot` call goes through.

## Running one configuration

```bash
dotnet run --project Plotly.Blazor.Benchmarks -c Release -f net10.0 -- --filter *SerializationBenchmarks*
```

Add `-f net8.0` to compare runtimes. Use `--job short` for a quick look and the default job for numbers
worth quoting. Results land in `BenchmarkDotNet.Artifacts/` (git-ignored) including a markdown table.

Close everything else first — these benchmarks allocate hundreds of megabytes per iteration at the
`PointHeavy1M` payload, and a busy machine produces noise that dwarfs the effects being measured.

## Sweeping the optimization levels

Every optimization step is a compile-time switch, so each one can be measured on its own:

| Level | Step | Wire format |
|---|---|---|
| 0 | v7.2.0, nothing enabled | — |
| 1 | per-type property metadata cache in `PlotlyConverter` | unchanged |
| 2 | compiled property accessors in `PlotlyConverter` | unchanged |
| 3 | `JsonElement` passthrough instead of the `ExpandoObject` tree | **changes** (1 of 38 goldens) |
| 4 | pre-serialized payload handed to JS | **changes** |
| 5 | binary encoding for homogeneous numeric data arrays | **changes** - default |

The default build is level 5. Level 1 is the highest level whose wire format is byte-identical to v7.2.0.

```bash
./sweep.ps1
```

```bash
./sweep.ps1 -Levels 0,1,2,3 -Payloads PointHeavy100K,PointHeavy1M -Job default
```

One BenchmarkDotNet process per level, sequentially, with a combined table at the end.

Two things about the sweep are worth understanding before trusting its output:

- **The level is passed as an environment variable, not as `-p:PlotlyOptLevel=`.** BenchmarkDotNet builds
  and runs its own generated project, and a command-line property does not reach that build — it would
  fall back to the default level and report the wrong code's numbers without any warning. MSBuild reads
  environment variables as properties, so an environment variable reaches every build in the tree.
- **The results table has an `Optimizations` column**, filled in by the child process that actually ran.
  That is what makes a sweep verifiable instead of merely plausible; if a level failed to propagate, the
  column says so.

Levels cannot be compared as BenchmarkDotNet ratios, because each level is a separate process. Compare the
`Mean` columns across the per-level tables, or read `BenchmarkDotNet.Artifacts/sweep/summary.csv`.

## Payloads

| Payload | Shape | What it stresses |
|---|---|---|
| `PointHeavy100K` | 1 trace, 100k points | per-value work: boxing, number formatting |
| `PointHeavy1M` | 1 trace, 1M points | same, plus GC pressure |
| `ObjectHeavy400Traces` | 400 traces, 250 points each | per-object reflection in `PlotlyConverter`, which walks all 84 declared properties of `Scatter` no matter how few are set |
| `LayoutOnly` | layout with 8 subplot axes, 100 shapes, 100 annotations | object-graph cost with no data arrays |

`ObjectHeavy400Traces` carries the same number of points as `PointHeavy100K`. Comparing the two
separates per-point cost from per-object cost — they respond to completely different optimizations.

## Methods

- **`current pipeline`** (baseline) — `PrepareJsInterop` builds an `ExpandoObject` tree, then Blazor's
  `JSRuntime` serializes that tree a second time. This is what ships.
- **`PrepareJsInterop only`** — the first pass in isolation, to show how the baseline splits between
  building the tree and serializing it.
- **`single pass, existing library options`** — one `JsonSerializer` pass with the options the library
  already defines. No new serialization code; this is the reference point for later work.

## Relation to the golden tests

The benchmarks say whether a change is faster. `Plotly.Blazor.Tests/Golden` says whether it still
produces the same JSON. A change needs both.
