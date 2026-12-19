# Join timing data with expansion counts collected outside the timed workload.
param(
    [string]$Report = "$PSScriptRoot/BenchmarkDotNet.Artifacts/stage4/results/OctileBenchmarks-report-full.json",
    [string]$Trx = "$PSScriptRoot/../TestResults/baseline.trx"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

[xml]$tests = Get-Content -LiteralPath $Trx -Raw
if ($tests.TestRun.ResultSummary.Counters.failed -ne '0') { throw "Failed tests in $Trx" }
$checks = @{}
$pattern = 'Search (\S+) (\w+) cost=(\d*) minimum=(\d*) expanded=(\d+)'
foreach ($hit in [regex]::Matches($tests.DocumentElement.InnerText, $pattern)) {
    $checks.Add("$($hit.Groups[1].Value)/$($hit.Groups[2].Value)", $hit.Groups)
}
if ($checks.Count -ne 112) { throw "Expected 112 scenario checks in $Trx" }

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
        Cost = $check[3].Value
        Minimum = $check[4].Value
        ExcessCost = if ($check[4].Length) { [int]$check[3].Value - [int]$check[4].Value }
        Expanded = [int]$check[5].Value
        MedianUs = [math]::Round($run.Statistics.Median / 1000, 3)
        P95Us = [math]::Round($run.Statistics.Percentiles.P95 / 1000, 3)
        AllocatedBytes = $run.Memory.BytesAllocatedPerOperation
    }
}
if ($checks.Count) { throw "Missing benchmark results for $($checks.Keys -join ', ')" }
$rows
