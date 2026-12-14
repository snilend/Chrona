param(
    [Parameter(Mandatory)][int]$ProcessId,
    [ValidateRange(60,86400)][int]$Seconds = 600
)
$ErrorActionPreference = 'Stop'
$process = Get-Process -Id $ProcessId
if ($process.ProcessName -ne 'Screeny') { throw 'Select the PID of the Advanced Screeny executable.' }
$cpu = $process.TotalProcessorTime
$timer = [Diagnostics.Stopwatch]::StartNew()
$memory = [Collections.Generic.List[double]]::new()
while ($timer.Elapsed.TotalSeconds -lt $Seconds) {
    Start-Sleep -Seconds 5
    $process.Refresh()
    if ($process.HasExited) { throw 'Screeny exited during measurement.' }
    $memory.Add($process.WorkingSet64 / 1MB)
}
$elapsed = $timer.Elapsed.TotalSeconds
$oneCore = 100 * ($process.TotalProcessorTime - $cpu).TotalSeconds / $elapsed
$summary = $memory | Measure-Object -Average -Maximum
[pscustomobject]@{
    Seconds = [Math]::Round($elapsed, 1)
    MeanWorkingSetMiB = [Math]::Round($summary.Average, 2)
    PeakSampledWorkingSetMiB = [Math]::Round($summary.Maximum, 2)
    FinalPrivateMiB = [Math]::Round($process.PrivateMemorySize64 / 1MB, 2)
    MeanCPUPercentOneCore = [Math]::Round($oneCore, 4)
    MeanCPUPercentMachine = [Math]::Round($oneCore / [Environment]::ProcessorCount, 4)
}
