# Builds MonitorOff.msi.
#
#   .\installer\build-msi.ps1
#
# Requires the .NET 8 SDK. The WiX toolset and the extensions it needs are
# installed automatically on first run.
[CmdletBinding()]
param(
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$root = Split-Path $PSScriptRoot -Parent
$dist = Join-Path $root 'dist'
$icon = Join-Path $root 'MonitorOff\Resources'
$output = Join-Path $PSScriptRoot 'MonitorOff.msi'

# 1. Publish the app.
& (Join-Path $root 'build.ps1') -Runtime $Runtime
if (-not (Test-Path (Join-Path $dist 'MonitorOff.exe'))) { throw 'Publish produced no MonitorOff.exe' }

# 2. Make sure WiX and its extensions are available.
#    Extension versions are pinned: `wix extension add` otherwise grabs the
#    latest (v7), which WiX 5 cannot load.
$wixVersion = '5.0.2'

if (-not (Get-Command wix -ErrorAction SilentlyContinue)) {
    Write-Host 'Installing the WiX toolset…' -ForegroundColor Cyan
    & dotnet tool install --global wix --version $wixVersion
    if ($LASTEXITCODE -ne 0) { throw 'Failed to install WiX. Install it with: dotnet tool install --global wix' }
    $env:PATH = "$env:PATH;$env:USERPROFILE\.dotnet\tools"
}

# -join forces a scalar. On a clean machine `wix extension list` prints nothing,
# and -match/-like against an *array* filters rather than compares — an empty
# array is falsy, so the check below silently skipped adding anything.
$installed = (& wix extension list --global 2>$null) -join "`n"

foreach ($extension in @('WixToolset.UI.wixext', 'WixToolset.Util.wixext')) {
    if ($installed -notlike "*$extension $wixVersion*") {
        Write-Host "Adding WiX extension $extension $wixVersion…" -ForegroundColor Cyan
        & wix extension add --global "$extension/$wixVersion"
        if ($LASTEXITCODE -ne 0) { throw "Failed to add WiX extension $extension" }
    }
}

# 3. Build the MSI.
$architecture = if ($Runtime -eq 'win-arm64') { 'arm64' } else { 'x64' }

& wix build (Join-Path $PSScriptRoot 'MonitorOff.wxs') `
    -arch $architecture `
    -bindpath "publish=$dist" `
    -bindpath "icon=$icon" `
    -ext WixToolset.UI.wixext `
    -ext WixToolset.Util.wixext `
    -o $output
if ($LASTEXITCODE -ne 0) { throw "wix build failed with exit code $LASTEXITCODE" }

$size = [math]::Round((Get-Item $output).Length / 1MB, 1)
Write-Host ''
Write-Host "Built $output ($size MB)" -ForegroundColor Green
Write-Host 'Double-click it to install, or: msiexec /i MonitorOff.msi'
Write-Host 'Silent install: msiexec /i MonitorOff.msi /qn'
