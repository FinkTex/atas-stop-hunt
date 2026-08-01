param([switch]$SkipBuild)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:APPDATA 'ATAS\Indicators'

if (Get-Process -Name 'OFT.Platform' -ErrorAction SilentlyContinue) {
    Write-Error 'ATAS is running and locks the indicator DLLs. Close ATAS and retry.'
}

if (-not $SkipBuild) { dotnet build -c Release }

$out = 'src/StopHunt/bin/Release/net10.0-windows'
foreach ($dll in 'StopHunt.dll', 'StopHunt.Core.dll') {
    Copy-Item (Join-Path $out $dll) $target -Force
    Write-Host "deployed $dll"
}
