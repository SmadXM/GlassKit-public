# Run from the repository root after a Release build.
$ErrorActionPreference = 'Stop'
$base = 'docs/design/021/performance'
foreach ($mode in 'Eco','Balanced','Glass') {
    $out = Join-Path $base "$mode-gpu.csv"
    $process = Start-Process "$PSScriptRoot/bin/Release/net10.0-windows/GlassKit.DesignGallery.exe" -ArgumentList "--bench $mode" -PassThru -WindowStyle Hidden
    $filter = "Name LIKE 'pid_$($process.Id)_%'"
    "timeUTC,engine,peakPercent,dedicatedMiB,sharedMiB" | Set-Content $out
    while (!$process.HasExited) {
        if (((Get-Date) - $process.StartTime).TotalSeconds -gt 115) { throw "Timeout for $mode" }
        $mem = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUProcessMemory -Filter $filter
        $eng = Get-CimInstance Win32_PerfFormattedData_GPUPerformanceCounters_GPUEngine -Filter $filter |
            Sort-Object UtilizationPercentage -Descending | Select-Object -First 1
        if ($mem -and $eng) {
            $dedicated = ($mem | Measure-Object DedicatedUsage -Sum).Sum / 1MB
            $shared = ($mem | Measure-Object SharedUsage -Sum).Sum / 1MB
            [string]::Format([cultureinfo]::InvariantCulture,'{0:O},{1},{2},{3:F2},{4:F2}',[datetime]::UtcNow,$eng.Name,$eng.UtilizationPercentage,$dedicated,$shared) | Add-Content $out
        }
        Start-Sleep -Milliseconds 400
    }
    if ($process.ExitCode) { throw "Benchmark exited with $($process.ExitCode)" }
    Get-Content "$base/$mode.csv"
}
