param(
    [switch]$Clean,
    [string]$OutDir = ''
)

$ErrorActionPreference = 'Stop'
$here = Split-Path -Parent $MyInvocation.MyCommand.Path
if (-not $OutDir) {
    $OutDir = Join-Path (Split-Path -Parent $here) 'packages\dsh-task-progress\overlay'
}
New-Item -ItemType Directory -Force -Path $OutDir | Out-Null

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
if (-not (Test-Path $csc)) {
    $csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework\v4.0.30319\csc.exe'
}
if (-not (Test-Path $csc)) {
    throw 'csc.exe (.NET Framework 4.x) not found'
}

$out = Join-Path $OutDir 'TaskProgressOverlay.exe'
if ($Clean -and (Test-Path $out)) { Remove-Item $out -Force }

$src = Join-Path $here 'TaskProgressOverlay.cs'

$fw = Split-Path -Parent $csc
$refs = @(
    'PresentationFramework.dll',
    'PresentationCore.dll',
    'WindowsBase.dll',
    'System.Xaml.dll',
    'System.Windows.Forms.dll',
    'System.Drawing.dll',
    'System.Web.Extensions.dll',
    'System.Core.dll',
    'System.Xml.dll'
)

$refArgs = @()
foreach ($name in $refs) {
    $candidate = Join-Path $fw $name
    if (-not (Test-Path $candidate)) { $candidate = Join-Path $fw "WPF\$name" }
    if (-not (Test-Path $candidate)) { throw "reference assembly not found: $name" }
    $refArgs += "/reference:$candidate"
}

& $csc /nologo /target:winexe /platform:anycpu /optimize+ /codepage:65001 `
    "/out:$out" `
    $refArgs `
    $src

if ($LASTEXITCODE -ne 0) { throw "csc failed with exit code $LASTEXITCODE" }
if (-not (Test-Path $out)) { throw 'output exe missing' }

$size = (Get-Item $out).Length
Write-Host "built: $out ($([math]::Round($size / 1KB, 1)) KB)"
