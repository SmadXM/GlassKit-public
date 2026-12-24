# From the repository root, Release x64. No forced collections or working set changes.
param([switch]$Controls,[switch]$SoftwareSeries)
$ErrorActionPreference='Stop'
$cases=if($SoftwareSeries){'softRelease'}elseif($Controls){'labDwm','accent','detach','software','solid','blank'}else{'reuse','release'}
foreach($mode in $cases){
    $suffix=if($SoftwareSeries){"--software"}elseif($Controls){"--control --$mode"}else{''}
    $out="docs/design/021/performance/$mode-gpu.csv"
    $p=Start-Process "$PSScriptRoot/bin/Release/net10.0-windows/GlassKit.NativePrototype.exe" -ArgumentList "--bench $mode $suffix" -PassThru -WindowStyle Hidden
    $filter="Name LIKE 'pid_$($p.Id)_%'"
    "timeUTC,engine,run100ns,elapsed100ns,loadPercent" | Set-Content $out
    $prior=@{}
    while(!$p.HasExited){
        if(((Get-Date)-$p.StartTime).TotalSeconds -gt 300){throw 'Timeout'}
        foreach($e in (Get-CimInstance Win32_PerfRawData_GPUPerformanceCounters_GPUEngine -Filter $filter)){
            $last=$prior[$e.Name]
            if($last -and $e.RunningTime -ge $last.RunningTime -and $e.Timestamp_Sys100NS -gt $last.Timestamp_Sys100NS -and ($e.RunningTime -or $e.Name.EndsWith('_3D'))){
                $run=$e.RunningTime-$last.RunningTime
                $elapsed=$e.Timestamp_Sys100NS-$last.Timestamp_Sys100NS
                [string]::Format([cultureinfo]::InvariantCulture,'{0:O},{1},{2},{3},{4:F6}',[datetime]::UtcNow,$e.Name,$run,$elapsed,100*$run/$elapsed) | Add-Content $out
            }
            $prior[$e.Name]=$e
        }
        Start-Sleep -Milliseconds 350
    }
    if($p.ExitCode){throw "Benchmark exited with $($p.ExitCode)"}
}
