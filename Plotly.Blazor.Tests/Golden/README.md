# Golden serialization tests

These tests pin down the JSON that actually reaches plotly.js, for a catalogue of representative charts.

Their job is to make changes to the serialization pipeline visible as a diff in this folder instead of as
a broken chart in someone's application.

## What exactly is compared

`WireFormat.ReactArguments` reproduces the argument list of `newPlot` / `react` — including
`PrepareJsInterop` — and `WireFormat.Serialize` then serializes it the way Blazor's `JSRuntime` does.
Both passes are part of the contract, so both are covered. A change that only alters the intermediate
representation but keeps the final JSON identical is invisible here, which is exactly the point.

Files are stored pretty-printed for reviewable diffs. Property order and raw number tokens are preserved,
so `0.0000001` versus `1E-07` is a failing test.

## One directory per wire format

The performance work is staged behind compile-time switches (`PlotlyOptLevel`, see the project file). Steps
1 and 2 are byte-identical to v7.2.0 and share `Expected`. Every step from 3 on gets its own directory, so a
format change is a directory diff instead of a rewritten history:

| Directory | Levels | Difference to `Expected` |
|---|---|---|
| `Expected` | 0, 1, 2 | — |
| `Expected-opt3` | 3 | 1 of 38 files, number formatting only (see below) |

The suite picks the directory from `ActiveOptimizations.WireFormatVariant`, so one test run covers whichever
level was built. Run it per level:

```bash
$env:PlotlyOptLevel='3'; dotnet test Plotly.Blazor.Tests; $env:PlotlyOptLevel=$null
```

### What level 3 changes

Exactly three values in one file, `numbers-small-and-large.json`:

| Value | `Expected` | `Expected-opt3` |
|---|---|---|
| `1e-7` | `0.0000001` | `1E-07` |
| `1e17` | `100000000000000000` | `1E+17` |
| `-0.0` | `0` | `-0` |

All three are the same numbers — `JSON.parse` gives identical results — but the shape of the token changes,
because numbers are no longer round-tripped through `decimal`. The other 37 files are byte-identical,
including every string, every property name and the order of everything.

## Accepting an intentional change

```bash
PLOTLY_UPDATE_GOLDEN=1 dotnet test Plotly.Blazor.Tests --filter FullyQualifiedName~GoldenSerializationTests
```

on PowerShell:

```bash
$env:PLOTLY_UPDATE_GOLDEN='1'; dotnet test Plotly.Blazor.Tests --filter FullyQualifiedName~GoldenSerializationTests; $env:PLOTLY_UPDATE_GOLDEN=$null
```

Then read the diff before committing. Every changed line is a chart that renders differently.

## Behaviour that is asserted on purpose, defects included

The catalogue records what the library does today, not what it should do. Three cases are worth knowing
about because they will change when the pipeline does:

- `numbers-small-and-large` — `1e-7` is written as `0.0000001` and `-0.0` loses its sign, because every
  number goes through `decimal`.
- `numbers-long-boundary` — `9007199254740993` survives exactly today. Any binary/`f8` encoding rounds it.
- `enum-flag-combined` — the `+` joining flag values is escaped by the default JSON encoder, so the wire
  value is `lines\u002Bmarkers`, not `lines+markers`. Switching to a relaxed encoder would change this.

`NumberRangeTests` goes further and covers the two known defects of the `decimal` conversion: values below
~1e-28 silently become zero, values above ~7.9e28 throw a `FormatException`. It asserts the defect at
levels 0 to 2 and the repaired behaviour from level 3 on, so the suite stays green at every level while
still failing if either side changes by accident.

`DataArrayConverterResolutionTests` documents why a converter aimed at trace data has to be a
`JsonConverterFactory`: `PlotlyConverter<T>.Write` passes property values as `object`, so converters are
resolved against `List<object>`, and a plain `JsonConverter<IList<object>>` never runs.
