# Baseline measurements

Reference numbers for the serialization path, measured per optimization level, so every step can be judged
on its own contribution.

```
BenchmarkDotNet v0.15.8, Windows 11 (10.0.26200.8875/25H2)
Intel Core Ultra 7 165H, 1 CPU, 22 logical and 16 physical cores
.NET SDK 10.0.400, .NET 10.0.11, X64 RyuJIT x86-64-v3, GC=Concurrent Workstation
Job: ShortRun (WarmupCount=3, IterationCount=3)
Reproduce: ./sweep.ps1 -Levels 0,1,2,3
```

**ShortRun means wide confidence intervals.** The `Error` column is half of a 99.9 % interval over three
iterations and is inflated by the t-distribution; `StdDev` is the useful column. The `current pipeline`
measurements on `PointHeavy100K` are the noisiest of the set (StdDev up to 9.5 ms on a 50 ms mean) and
should not be compared across levels. Re-measure on the default job before quoting a percentage.

## Per level

Mean, and allocated bytes per operation.

### PointHeavy100K — 1 trace, 100k points

| Level | current pipeline | single pass |
|---|---:|---:|
| 0 baseline | 51.2 ms / 19.15 MB | 14.81 ms / 2.75 MB |
| 1 property plan cache | 43.2 ms / 19.07 MB | 14.65 ms / 2.67 MB |
| 2 compiled accessors | 56.3 ms / 19.07 MB | 14.64 ms / 2.67 MB |
| 3 JsonElement passthrough | **25.3 ms / 7.63 MB** | 15.14 ms / 2.67 MB |

Levels 1 and 2 do not move this payload, which is the expected result: a handful of objects and 200 000
numbers. The `current pipeline` column at level 2 is noise, not a regression.

Level 3 is the first step that touches it, and it is worth **2.0x** against baseline with **2.5x** fewer
allocations — this is the payload shape most charts actually have.

### ObjectHeavy400Traces — 400 traces, 250 points each (same 100k points)

| Level | current pipeline | single pass |
|---|---:|---:|
| 0 baseline | 93.1 ms / 38.26 MB | 58.6 ms / 20.83 MB |
| 1 property plan cache | 45.4 ms / 20.24 MB | 15.4 ms / 2.82 MB |
| 2 compiled accessors | 45.7 ms / 20.24 MB | 17.0 ms / 2.82 MB |
| 3 JsonElement passthrough | 42.5 ms / **7.95 MB** | 19.4 ms / 2.82 MB |

Level 1 is worth **2.0x** on the current pipeline and **3.8x** on one pass, with allocations down 7x.
Level 2 adds nothing here; the difference is inside its own standard deviation.

Level 3 barely moves the clock on this payload (42.5 against 45.4 ms, inside the noise) but cuts
allocations another **2.5x**. For Blazor Server that matters on its own: allocation rate per `React` call
is what decides whether a 10 Hz dashboard keeps the GC quiet.

### LayoutOnly — 8 subplot axes, 100 shapes, 100 annotations, no data

| Level | current pipeline | single pass |
|---|---:|---:|
| 0 baseline | 4085 µs / 1.97 MB | 3997 µs / 1.80 MB |
| 1 property plan cache | 240 µs / 178 KB | 91.9 µs / 7.81 KB |
| 2 compiled accessors | 203 µs / 178 KB | 60.0 µs / 7.81 KB |
| 3 JsonElement passthrough | **98.2 µs / 37.5 KB** | 61.1 µs / 7.81 KB |

Level 1 is worth **17x** on the current pipeline and **44x** on one pass, allocations down 230x.
Level 2 adds a further **1.2x / 1.5x** — this is the only payload where reading properties dominates
enough for compiled accessors to show up at all.
Level 3 adds **2.4x** on top of level 1, allocations down another 4.7x. Baseline to level 3 on this
payload is **42x faster and 54x less allocated**.

## What each step is worth, in one sentence

- **Level 1, property plan cache.** The clear win. Large on anything with many objects, nothing on
  payloads with few objects and many points, wire format byte-identical.
- **Level 2, compiled accessors.** Measurable only on `LayoutOnly`, and only in absolute terms worth
  140 µs. Against that it pays one `Expression.Compile()` per property per type on first use — which in
  Blazor WebAssembly runs on the interpreter and lands on first-chart latency, the one place where this
  library is most latency-sensitive. **Off by default** for that reason; `-p:PlotlyOptLevel=2` turns it on
  for anyone who has measured their own case and disagrees.
- **Level 3, `JsonElement` passthrough.** The second clear win, and the first one that helps the payload
  shape most charts have: 2.0x on `PointHeavy100K`, 2.4x on `LayoutOnly`, and 2.5x fewer allocations
  everywhere. It also ends both defects of the `decimal` conversion. It changes the wire format, but far
  less than expected — 1 of 38 golden files, number token formatting only.
  See `Plotly.Blazor.Tests/Golden/README.md`.

## The call shapes two real products use

`ProductShapeBenchmarks`, modelled on what LayTec's BaseUnit scope chart and LayTec.Core actually call.
Both are Blazor Server. Mean and allocated bytes per operation, ShortRun.

| Call | Frequency | 0 = v7.2.0 | 1 | 3 | 5 | 0 → 5 |
|---|---|---:|---:|---:|---:|---:|
| Scope `React`, 14 traces x 1000 pts | user action | 8206 µs / 2470 KB | 5217 µs / 1831 KB | 3389 µs / 635 KB | **897 µs / 615 KB** | **9.1x / 4.0x** |
| Scope cursor `Relayout`, 4 shapes | **~20 Hz on hover** | 121 µs / 57.7 KB | 25.8 µs / 7.2 KB | **6.3 µs / 2.1 KB** | 6.3 µs / 2.1 KB | **19x / 27x** |
| Core UI `Restyle`, 1 trace x 10000 pts | user action | 2954 µs / 1348 KB | 3150 µs / 1290 KB | 2246 µs / 464 KB | **535 µs / 429 KB** | **5.5x / 3.1x** |
| Core UI own `ReactWithButtons`, 5 x 10000 | **20-100 Hz** | 7613 µs / 942 KB | 6485 µs / 573 KB | 6722 µs / 573 KB | 6.5 ms / 573 KB | **1.17x / 1.64x** |
| Scope `ExtendTraces` | ~25 Hz | not on this path at any level | | | | 1.0x |

Two results here are worth more than the rest:

**The cursor relayout is the best case in the whole exercise: 19x faster, 27x less allocated.** It is a tiny
payload on a 20 Hz path, and it was the one call nobody was looking at. Almost all of it is already collected
at level 3; the binary encoding adds nothing because four shapes contain no numeric array long enough.

**Core UI's own react barely moves.** It reimplements react with its own `JsonSerializerOptions` and its own
`JSON.parse`, so only the `PlotlyConverter` improvements can reach it - and the binary encoding cannot, because
`BinaryDataConverter` is internal and not in their options. Their highest-frequency path gains 1.17x in time
and 1.64x in allocations, full stop. Getting more there is a decision on their side (consolidate onto the
library's `React`) or on ours (make the converter public).

**Reading these numbers.** Each level is a separate process, so cross-level comparisons carry between-run
drift that a tight `StdDev` inside one run does not protect against. Two apparent regressions in the first
pass turned out to be exactly that and disappeared when re-measured back to back with the default job:
`Restyle` at level 1 (3770 µs, actually 3150 µs) and `ReactWithButtons` at level 3 (10956 µs, actually
6722 µs). Identical allocation figures across levels are the tell that the code path did not change.

## React-only streaming in Blazor WebAssembly

Measured in a browser with `Plotly.Blazor.Examples/Components/LiveReactChart.razor`, which streams live data
using `React()` alone. 5 traces holding a rolling window of 10,000 points each - 100,000 numbers per frame -
which is the shape a multi-channel measurement chart actually has. Median over 10 to 80 frames.

| Level | React median | min | max | achieved | vs level 1 |
|---|---:|---:|---:|---:|---:|
| 1 property plan cache | 6674 ms | 6332 ms | 7101 ms | 0.1 Hz | 1.0x |
| 3 JsonElement passthrough | 3159 ms | 3090 ms | 3282 ms | 0.3 Hz | **2.1x** |
| 5 + binary data | **510 ms** | 475 ms | 590 ms | **1.9 Hz** | **13.1x** |

The 2.1x for level 3 lines up with the 2.0x measured on `PointHeavy100K` on desktop, which is a useful
consistency check between two completely different harnesses. The binary encoding then adds another 6.2x.

This is the environment where the serialization cost hurts most, and it had never been measured: WebAssembly
runs the reflection-heavy write path on the browser's .NET runtime. Seven seconds per frame at level 1 for a
payload that desktop .NET serializes in about 45 ms.

**What this does not say.** 510 ms per frame is still not a live dashboard. React-only streaming at this data
volume is roughly a 2 Hz path in WebAssembly even with everything switched on. And on Blazor Server the
conclusion inverts: the .NET side would be desktop-fast, but 100,000 numbers per frame is about 3.9 MB of
json text, or 2.1 MB encoded (derived from the wire measurements above). At 2 Hz that is megabytes per second
through one SignalR connection, which head-of-line blocking turns into a frozen UI.

So `ExtendTrace` remains the right call for streaming on Blazor Server - not because plotly.js draws it
faster, it does not, but because it sends 100 numbers per frame instead of 100,000.

## Where the remaining gap is

At level 3, `PrepareJsInterop only` accounts for 23.8 ms of the 25.3 ms measured for the whole pipeline on
`PointHeavy100K`. Blazor's second pass has become almost free, because it now copies raw json instead of
walking a dictionary tree — so the double pass is no longer the thing to attack.

What is left is that level 3 still writes the payload twice: once into the `JsonElement`, once out of it.
`single pass` sits at 15.1 ms against 25.3 ms, so roughly **1.7x** remains for level 4, which hands JS a
payload that was serialized exactly once. That step needs a change on the JavaScript side and cannot be
verified without a browser.

## Correction to an earlier reading

An earlier single run had `single pass` on `LayoutOnly` at 9.43 ms against 4.09 ms for the current
pipeline, and that 2.3x inversion was used as the motivation for the property plan cache. **It does not
reproduce.** At level 0 the sweep measures 3997 µs against 4085 µs, a ratio of 0.98, which is what the
structure of the two paths predicts. The 9.43 ms was an outlier.

The cache itself stands on its own: its effect reproduced across three independent runs. The story told
around it was wrong, and the level sweep is what caught it — which is the point of measuring each step
separately rather than a single before-and-after.

## What the numbers say about the remaining work

- Object count and point count are separate problems. Levels 1 and 2 do nothing for `PointHeavy1M`;
  a binary data encoding will do nothing for `ObjectHeavy400Traces` or `LayoutOnly`. Any claim of
  "N times faster" has to name the payload shape.
- `single pass` is 3x faster than the current pipeline on point-heavy payloads and allocates 7x less, and
  that gap is now the largest remaining one. Collecting it needs a transport that accepts pre-serialized
  JSON, because `IJSRuntime` cannot be given custom `JsonSerializerOptions` — levels 3 and 4.
- The wire format is byte-identical across levels 0, 1 and 2: all 38 golden files in
  `Plotly.Blazor.Tests/Golden/Expected` pass unmodified at every level, on net8.0, net9.0 and net10.0.
