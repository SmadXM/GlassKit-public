# Delta per engine, same time units for numerator and denominator (100 ns).
$ErrorActionPreference='Stop'
foreach($mode in 'Eco','Balanced','Glass') {
    $out="docs/design/021/performance/$mode-raw.csv"
    $process=Start-Process "$PSScriptRoot/bin/Release/net10.0-windows/GlassKit.DesignGallery.exe" -ArgumentList "--sample $mode" -PassThru -WindowStyle Hidden
    $filter="Name LIKE 'pid_$($process.Id)_%'"
    "timeUTC,engine,run100ns,elapsed100ns,loadPercent" | Set-Content $out
    $prior=@{}
    while(!$process.HasExited) {
        if (((Get-Date) - $process.StartTime).TotalSeconds -gt 60) { throw "Timeout for $mode" }
        $engines=Get-CimInstance Win32_PerfRawData_GPUPerformanceCounters_GPUEngine -Filter $filter
        foreach($engine in $engines) {
            $name=$engine.Name
            $last=$prior[$name]
            if ($last -and $engine.RunningTime -ge $last.RunningTime -and $engine.Timestamp_Sys100NS -gt $last.Timestamp_Sys100NS) {
                $run=$engine.RunningTime-$last.RunningTime
                $elapsed=$engine.Timestamp_Sys100NS-$last.Timestamp_Sys100NS
                if ($engine.RunningTime -or $name.EndsWith('_3D')) {
                    [string]::Format([cultureinfo]::InvariantCulture,'{0:O},{1},{2},{3},{4:F6}',[datetime]::UtcNow,$name,$run,$elapsed,100*$run/$elapsed) | Add-Content $out
                }
            }
            $prior[$name]=$engine
        }
        Start-Sleep -Milliseconds 350
    }
    if ($process.ExitCode) { throw "GPU probe exited with $($process.ExitCode)" }
}
