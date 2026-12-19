# Pair movement benchmarks with independent cost and reachability checks.
param(
    [string]$Report = "$PSScriptRoot/BenchmarkDotNet.Artifacts/movement/results/MovementBenchmarks-report-full.json",
    [string]$Trx = "$PSScriptRoot/../TestResults/baseline.trx",
    [switch]$OriginalAndCompatibilityOnly,
    [switch]$IncludeServer
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

[xml]$tests = Get-Content -LiteralPath $Trx -Raw
if ($tests.TestRun.ResultSummary.Counters.failed -ne '0') { throw "Failed tests in $Trx" }

$checks = @{}
$pattern = '(?:Search|Movement) (\S+) (Server|OriginalManhattan|OptimalOctile|Compatibility|ServerRules|NoCornerCutting) cost=(\d*) minimum=(\d*)'
foreach ($hit in [regex]::Matches($tests.DocumentElement.InnerText, $pattern)) {
    $method = switch ($hit.Groups[2].Value) {
        'OriginalManhattan' { 'Original' }
        'OptimalOctile' { 'LegacyOctile' }
        default { $_ }
    }
    $checks.Add("$($hit.Groups[1].Value)/$method", $hit.Groups)
}
if ($checks.Count -ne 84) { throw "Expected 84 scenario checks in $Trx" }
if ($OriginalAndCompatibilityOnly -or $IncludeServer) {
    if ($OriginalAndCompatibilityOnly -and $IncludeServer) { throw "Choose one report subset." }
    $methods = if ($IncludeServer) { 'Original','Compatibility','Server' } else { 'Original','Compatibility' }
    foreach ($key in @($checks.Keys)) {
        if (($key -split '/')[1] -notin $methods) { $checks.Remove($key) }
    }
    if ($checks.Count -ne 14 * $methods.Count) { throw "Expected 14 cases per selected method in $Trx" }
}

$data = Get-Content -LiteralPath $Report -Raw | ConvertFrom-Json
$rows = foreach ($run in $data.Benchmarks) {
    $map = $run.Parameters -replace '^Map=', ''
    $key = "$map/$($run.Method)"
    $check = $checks[$key]
    if (!$check -or $run.Statistics.N -ne 15 -or $run.Statistics.Median -le 0) {
        throw "Unexpected or incomplete benchmark for $key"
    }
    $checks.Remove($key)
    [pscustomobject]@{
        Map = $map
        Method = $run.Method
        Status = if ($check[3].Length) { 'Found' } else { 'NoPath' }
        Cost = $check[3].Value
        Minimum = $check[4].Value
        MedianUs = [math]::Round($run.Statistics.Median / 1000, 3)
        P95Us = [math]::Round($run.Statistics.Percentiles.P95 / 1000, 3)
        AllocatedBytes = $run.Memory.BytesAllocatedPerOperation
    }
}
if ($checks.Count) { throw "Missing benchmark results for $($checks.Keys -join ', ')" }
$rows
