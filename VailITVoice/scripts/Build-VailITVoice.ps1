<#
.SYNOPSIS
    Builds both editions of VailITVoice into the "publish" folder.

.DESCRIPTION
    publish\Net10   .NET 10 edition (~21 MB). Needs the .NET 10 Desktop Runtime on the PC:
                        winget install Microsoft.DotNet.DesktopRuntime.10
                    Use -SelfContained to bundle the runtime instead (~185 MB, nothing to install).
    publish\Net48   .NET Framework 4.8 edition (~23 MB). Uses the .NET Framework built into Windows 10/11.

    Both editions come from ONE project (src\VailITVoice) that targets net10.0-windows and net48.
    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10

.PARAMETER Edition
    Net10, Net48 or Both (default).

.PARAMETER SelfContained
    Bundle the .NET 10 runtime into the .NET 10 edition (larger download, no runtime to install).

.EXAMPLE
    .\scripts\Build-VailITVoice.ps1
.EXAMPLE
    .\scripts\Build-VailITVoice.ps1 -Edition Net10 -SelfContained
#>
[CmdletBinding()]
param(
    [ValidateSet('Net10', 'Net48', 'Both')]
    [string]$Edition = 'Both',
    [switch]$SelfContained
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'publish'
$project = Join-Path $root 'src\VailITVoice\VailITVoice.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if ($Edition -in 'Net10', 'Both') {
    $out = Join-Path $publish 'Net10'
    Write-Host "Building .NET 10 edition -> $out" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    if ($SelfContained) {
        dotnet publish $project -f net10.0-windows -c Release -r win-x64 --self-contained true `
            -p:PublishSingleFile=true -p:DebugType=none -o $out
    }
    else {
        dotnet publish $project -f net10.0-windows -c Release -r win-x64 --self-contained false -p:DebugType=none -o $out
    }
    if ($LASTEXITCODE -ne 0) { throw ".NET 10 build failed." }
}

if ($Edition -in 'Net48', 'Both') {
    $out = Join-Path $publish 'Net48'
    Write-Host "Building .NET Framework 4.8 edition -> $out" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    dotnet publish $project -f net48 -c Release -r win-x64 -p:DebugType=none -o $out
    if ($LASTEXITCODE -ne 0) { throw ".NET Framework 4.8 build failed." }
}

Write-Host ""
Write-Host "Done. Install with:" -ForegroundColor Green
Write-Host "  .\scripts\Install-VailITVoice.ps1 -Edition Net10"
Write-Host "  .\scripts\Install-VailITVoice.ps1 -Edition Net48"
Write-Host "Or just run publish\<Edition>\VailITVoice.exe directly."
