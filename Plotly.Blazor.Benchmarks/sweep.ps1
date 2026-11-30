<#
.SYNOPSIS
    Measures every optimization level of Plotly.Blazor on its own and prints one comparison table.

.DESCRIPTION
    The optimization steps are compile-time switches (see PlotlyOptLevel in Plotly.Blazor.csproj), so each
    level needs its own build. BenchmarkDotNet builds and runs its own generated project, so passing
    -p:PlotlyOptLevel to 'dotnet run' is not enough: that build would fall back to the default level and
    the numbers would silently belong to the wrong code.

    The level is therefore set as an environment variable. MSBuild reads environment variables as
    properties, so every build in the process tree - including BenchmarkDotNet's - picks it up. The
    'Optimizations' column of each results table states what the measured child process was compiled with,
    which is what makes the sweep verifiable rather than merely plausible.

    One BenchmarkDotNet process per level, sequentially. Several jobs inside a single process would each
    rebuild the same library into the same output path, and the last build would win for all of them.

.PARAMETER Levels
    Which levels to measure. Default 0..2, the levels that keep the wire format byte-identical.

.PARAMETER Payloads
    Payload shapes to measure, comma separated. Default skips PointHeavy1M, which dominates wall clock.

.PARAMETER Job
    BenchmarkDotNet job. 'short' for a quick answer, 'default' for numbers worth quoting.

.EXAMPLE
    ./sweep.ps1
.EXAMPLE
    ./sweep.ps1 -Levels 0,1,2,3 -Job default -Payloads PointHeavy100K,PointHeavy1M
#>
param(
    [int[]]  $Levels   = @(0, 1, 2),
    [string[]] $Payloads = @('PointHeavy100K', 'ObjectHeavy400Traces', 'LayoutOnly'),
    [ValidateSet('dry', 'short', 'medium', 'long', 'default')]
    [string] $Job      = 'short',
    [ValidateSet('net8.0', 'net10.0')]
    [string] $Framework = 'net10.0'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$sweepRoot = Join-Path $PSScriptRoot 'BenchmarkDotNet.Artifacts/sweep'
$null = New-Item -ItemType Directory -Force $sweepRoot

$env:PLOTLY_BENCH_PAYLOADS = $Payloads -join ","
$rows = [System.Collections.Generic.List[object]]::new()

foreach ($level in $Levels) {
    Write-Host "=== PlotlyOptLevel=$level ===" -ForegroundColor Cyan

    $artifacts = Join-Path $sweepRoot "opt$level"
    $runArgs = @('--filter', '*SerializationBenchmarks*', '--artifacts', $artifacts)
    if ($Job -ne 'default') { $runArgs = @('--job', $Job) + $runArgs }

    # Picked up by every MSBuild invocation below this point, BenchmarkDotNet's own build included.
    $env:PlotlyOptLevel = $level

    dotnet run -c Release -f $Framework -- @runArgs

    if ($LASTEXITCODE -ne 0) { throw "level $level failed with exit code $LASTEXITCODE" }

    $csv = Get-ChildItem -Path $artifacts -Recurse -Filter '*-report.csv' | Select-Object -First 1
    if (-not $csv) { throw "no csv report for level $level" }

    # BenchmarkDotNet writes the csv with the current culture's list separator, which is ';' on a German
    # machine and ',' elsewhere. Guessing from the header keeps the script working on both.
    $header = Get-Content $csv.FullName -TotalCount 1
    $delimiter = if (($header -split ';').Count -gt ($header -split ',').Count) { ';' } else { ',' }

    foreach ($row in Import-Csv $csv.FullName -Delimiter $delimiter) {
        $rows.Add([pscustomobject]@{
            Level        = $level
            Payload      = $row.Shape
            Method       = $row.Method
            Mean         = $row.Mean
            StdDev       = $row.StdDev
            Allocated    = $row.Allocated
            CompiledWith = $row.Optimizations
        })
    }
}

$env:PLOTLY_BENCH_PAYLOADS = $null
$env:PlotlyOptLevel = $null

Write-Host ''
Write-Host '=== sweep summary ===' -ForegroundColor Green
$rows |
    Sort-Object Payload, Method, Level |
    Format-Table -AutoSize

$summary = Join-Path $sweepRoot 'summary.csv'
$rows | Export-Csv -Path $summary -NoTypeInformation
Write-Host "csv written to $summary"
