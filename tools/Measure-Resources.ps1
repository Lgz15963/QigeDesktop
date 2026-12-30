# 只读采样。按进程 ID 匹配同名主进程和桌面恢复保护进程，避免工作集中的共享页重复计入。
[CmdletBinding()]
param(
    [ValidateRange(1,3600)][int]$Seconds=75,
    [string]$CsvPath
)
$ErrorActionPreference='Stop'
$processes=@(Get-Process -Name QigeDesk -ErrorAction SilentlyContinue)
if(!$processes.Count){throw '请启动栖格桌面后再采样。'}
$cores=[Environment]::ProcessorCount
$instances=@{}
$rows=[Collections.Generic.List[object]]::new()
try {
    $category=[Diagnostics.PerformanceCounterCategory]::new('Process')
    foreach($name in $category.GetInstanceNames()) {
        if($name -ne 'QigeDesk' -and $name -notlike 'QigeDesk#*'){continue}
        $idCounter=[Diagnostics.PerformanceCounter]::new('Process','ID Process',$name)
        $workingSet=[Diagnostics.PerformanceCounter]::new('Process','Working Set - Private',$name)
        $instances[[int]$idCounter.RawValue]=@($idCounter,$workingSet)
    }
    $clock=[Diagnostics.Stopwatch]::StartNew()
    for($i=0;$i -le $Seconds;$i++) {
        $delay=$i*1000-$clock.ElapsedMilliseconds
        if($delay -gt 0){Start-Sleep -Milliseconds $delay}
        foreach($app in $processes) {
            $app.Refresh()
            $pair=$instances[$app.Id]
            if($app.HasExited -or !$pair -or $pair[0].RawValue -ne $app.Id){
                throw '采样期间进程或性能计数器实例发生变化，请重新采样。'
            }
            $rows.Add([pscustomobject]@{
                Sample=$i
                PID=$app.Id
                TimeSec=[math]::Round($clock.Elapsed.TotalSeconds,4)
                CpuMs=$app.TotalProcessorTime.TotalMilliseconds
                PrivateMiB=[math]::Round($pair[1].RawValue/1MB,3)
                CommitMiB=[math]::Round($app.PrivateMemorySize64/1MB,3)
                Threads=$app.Threads.Count
                Handles=$app.HandleCount
            })
        }
    }
    if($CsvPath){$rows | Export-Csv -LiteralPath $CsvPath -Encoding UTF8 -NoClobber -NoTypeInformation}
    function Get-QigeSampleSummary($Series,$Label) {
        $elapsed=$Series[-1].TimeSec-$Series[0].TimeSec
        $cost=($Series[-1].CpuMs-$Series[0].CpuMs)/$elapsed
        $memory=$Series | Measure-Object -Property PrivateMiB -Average -Maximum
        [pscustomobject]@{
            PID=$Label
            Seconds=[math]::Round($elapsed,1)
            PrivateMiB=[math]::Round($memory.Average,1)
            PeakMiB=[math]::Round($memory.Maximum,1)
            CommitMiB=[math]::Round(($Series | Measure-Object -Property CommitMiB -Average).Average,1)
            CPUpercent=[math]::Round($cost/10/$cores,4)
            Threads=$Series[-1].Threads
            Handles=$Series[-1].Handles
        }
    }
    foreach($app in $processes) {
        Get-QigeSampleSummary @($rows | Where-Object PID -eq $app.Id) $app.Id
    }
    $totals=foreach($group in ($rows | Group-Object Sample)) {
        $total=@{TimeSec=$group.Group[0].TimeSec}
        foreach($key in 'CpuMs','PrivateMiB','CommitMiB','Threads','Handles'){
            $total[$key]=($group.Group | Measure-Object -Property $key -Sum).Sum
        }
        [pscustomobject]$total
    }
    Get-QigeSampleSummary @($totals) '合计'
} finally {
    foreach($pair in $instances.Values){foreach($counter in $pair){$counter.Dispose()}}
    foreach($app in $processes){$app.Dispose()}
}
