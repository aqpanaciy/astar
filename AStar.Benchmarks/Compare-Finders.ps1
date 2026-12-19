# Join the two BenchmarkDotNet suites and the matching Release test run.
param(
    [string]$Artifacts = "$PSScriptRoot/BenchmarkDotNet.Artifacts",
    [string]$Trx = "$PSScriptRoot/../TestResults/baseline.trx"
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

[xml]$tests = Get-Content -LiteralPath $Trx -Raw
if ($tests.TestRun.ResultSummary.Counters.failed -ne '0') { throw "Failed tests in $Trx" }
$checks = @{}
$pattern = '(?<map>(?:Short|Long)-\w+) (?<estimate>None|Chebyshev|Manhattan) original=(?<cost>\d*) optimal=(?<min>\d*) serverNodes=(?<nodes>\d+)'
foreach ($hit in [regex]::Matches($tests.DocumentElement.InnerText, $pattern)) {
    $key = $hit.Groups['estimate'].Value + '/' + $hit.Groups['map'].Value
    $checks.Add($key, $hit.Groups)
}
if ($checks.Count -ne 42) { throw "Expected 42 scenario checks in $Trx" }

$results = @{}
foreach ($file in 'server-three/results/ComparisonBenchmarks-report-full.json',
                  'server-homing/results/PathBenchmarks-report-full.json') {
    $report = Get-Content -LiteralPath (Join-Path $Artifacts $file) -Raw | ConvertFrom-Json
    foreach ($row in $report.Benchmarks) {
        $params = @{}
        foreach ($part in $row.Parameters.Split('&')) {
            $name, $value = $part.Split('=')
            $params.Add($name, $value)
        }
        $estimate = if ($params.ContainsKey('Estimate')) { $params.Estimate } else { 'Manhattan' }
        $key = "$estimate/$($params.Map)"
        if (!$checks.ContainsKey($key) -or $row.Statistics.N -ne 15 -or $row.Statistics.Median -le 0) {
            throw "Unexpected or incomplete measurement for $key in $file"
        }
        $results.Add("$key/$($row.Method)", $row)
    }
}

foreach ($key in ($checks.Keys | Sort-Object)) {
    $estimate, $map = $key.Split('/')
    $check = $checks[$key]
    $record = [ordered]@{
        Estimate = $estimate
        Map = $map
        ServerAndOriginalCost = $check['cost'].Value
        MinimumCost = $check['min'].Value
        ServerNodes = [int]$check['nodes'].Value
    }
    foreach ($method in 'Server', 'Original', 'Optimal') {
        $row = $results["$key/$method"]
        if ($method -eq 'Optimal' -and $estimate -eq 'Manhattan') {
            $record["${method}MedianUs"] = $null
            $record["${method}P95Us"] = $null
            $record["${method}Bytes"] = $null
            continue
        }
        if (!$row) { throw "Missing $method for $key" }
        $record["${method}MedianUs"] = [math]::Round($row.Statistics.Median / 1000, 3)
        $record["${method}P95Us"] = [math]::Round($row.Statistics.Percentiles.P95 / 1000, 3)
        $record["${method}Bytes"] = $row.Memory.BytesAllocatedPerOperation
    }
    [pscustomobject]$record
}
