# Builds the portable MonitorOff.exe.
#
#   .\build.ps1            # dist\MonitorOff.exe — self-contained, no prerequisites
#   .\build.ps1 -Framework # much smaller, needs the .NET 8 Desktop Runtime installed
#
# Requires the .NET 8 SDK: https://dotnet.microsoft.com/download/dotnet/8.0
[CmdletBinding()]
param(
    [switch]$Framework,
    [string]$Runtime = 'win-x64'
)

$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot

$project = Join-Path $PSScriptRoot 'MonitorOff\MonitorOff.csproj'
$dist = Join-Path $PSScriptRoot 'dist'

if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }

$arguments = @(
    'publish', $project,
    '-c', 'Release',
    '-r', $Runtime,
    '-o', $dist,
    '-p:PublishSingleFile=true'
)

if ($Framework) {
    $arguments += '--self-contained', 'false'
} else {
    $arguments += '--self-contained', 'true'
    $arguments += '-p:EnableCompressionInSingleFile=true'
    $arguments += '-p:IncludeNativeLibrariesForSelfExtract=true'
}

& dotnet @arguments
if ($LASTEXITCODE -ne 0) { throw "dotnet publish failed with exit code $LASTEXITCODE" }

Remove-Item (Join-Path $dist '*.pdb') -Force -ErrorAction SilentlyContinue

$exe = Join-Path $dist 'MonitorOff.exe'
$size = [math]::Round((Get-Item $exe).Length / 1MB, 1)

Write-Host ''
Write-Host "Built $exe ($size MB)" -ForegroundColor Green
Write-Host 'Run it directly, or build an installer with: .\installer\build-msi.ps1'
