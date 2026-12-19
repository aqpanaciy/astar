# Compare full JSON reports from two complete runs of the original pathfinder.
param(
    [string]$First = "$PSScriptRoot/BenchmarkDotNet.Artifacts/series1",
    [string]$Second = "$PSScriptRoot/BenchmarkDotNet.Artifacts/series2"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

function Read-BaselineReport([string]$Directory) {
    $file = Join-Path $Directory 'results/PathBenchmarks-report-full.json'
    $report = Get-Content -LiteralPath $file -Raw | ConvertFrom-Json
    $cases = @{}
    foreach ($row in $report.Benchmarks) {
        if ($row.Method -ne 'Original') { continue }
        $key = $row.Parameters
        if ($cases.ContainsKey($key) -or $row.Statistics.N -ne 15 -or $row.Statistics.Median -le 0) {
            throw "Duplicate or incomplete measurement for $key in $file"
        }
        $cases[$key] = $row
    }
    if ($cases.Count -ne 14) { throw "Expected 14 original scenarios in $file" }
    return $cases
}

$a = Read-BaselineReport $First
$b = Read-BaselineReport $Second
foreach ($key in ($a.Keys | Sort-Object)) {
    if (!$b.ContainsKey($key)) { throw "Missing scenario $key in second report" }
    $x = $a[$key].Statistics
    $y = $b[$key].Statistics
    [pscustomobject]@{
        Scenario = $key -replace '^Map=', ''
        Median1Us = [math]::Round($x.Median / 1000, 3)
        Median2Us = [math]::Round($y.Median / 1000, 3)
        DeltaPct = [math]::Round(100 * ($y.Median / $x.Median - 1), 2)
        P95_1Us = [math]::Round($x.Percentiles.P95 / 1000, 3)
        P95_2Us = [math]::Round($y.Percentiles.P95 / 1000, 3)
        Bytes1 = $a[$key].Memory.BytesAllocatedPerOperation
        Bytes2 = $b[$key].Memory.BytesAllocatedPerOperation
    }
}
