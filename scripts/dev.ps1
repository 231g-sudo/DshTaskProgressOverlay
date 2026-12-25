param(
    [switch]$Build,
    [switch]$Restart,
    [switch]$Tail,
    [int]$Lines = 30
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$exe = Join-Path $root 'packages\dsh-task-progress\overlay\TaskProgressOverlay.exe'
$logFile = Join-Path $root 'logs\plugin.log'
$overlayLog = Join-Path $root 'packages\dsh-task-progress\overlay\.dsh-progress\overlay.log'

if ($Build) {
    Get-Process TaskProgressOverlay -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Seconds 1
    & (Join-Path $root 'overlay\build.ps1')
}

if ($Restart) {
    Get-Process TaskProgressOverlay -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
    cmd /c start "" "$exe" dsh-progress-v1
    Start-Sleep -Seconds 2
    Get-Process TaskProgressOverlay -ErrorAction SilentlyContinue | Select-Object Id, StartTime
}

if ($Tail) {
    Write-Host "--- plugin.log ---"
    if (Test-Path $logFile) { Get-Content $logFile -Encoding UTF8 -Tail $Lines }
    Write-Host "--- overlay.log ---"
    if (Test-Path $overlayLog) { Get-Content $overlayLog -Encoding UTF8 -Tail $Lines }
}

if (-not ($Build -or $Restart -or $Tail)) {
    Write-Host 'usage: dev.ps1 [-Build] [-Restart] [-Tail [-Lines N]]'
    Write-Host "exe:  $exe"
    Write-Host "log:  $logFile"
}
