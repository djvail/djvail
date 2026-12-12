<#
.SYNOPSIS
    Builds both editions of VailITTopDisk into the "publish" folder.

.DESCRIPTION
    publish\Net10   .NET 10 edition. By default one self-contained VailITTopDisk.exe (~47 MB) with the
                    .NET runtime inside: copy it anywhere and run it, nothing to install.
    publish\Net48   .NET Framework 4.8 edition. A ~290 KB VailITTopDisk.exe (+ .exe.config) that uses
                    the .NET Framework built into Windows 10 and 11.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10
    (Visual Studio 2022 17.14+/2026 includes it.) The SDK also builds the 4.8 edition.

.PARAMETER Edition
    Net10, Net48 or Both (default).

.PARAMETER FrameworkDependent
    Build the .NET 10 edition WITHOUT the runtime inside (about 0.5 MB). The PC then needs the
    ".NET 10 Desktop Runtime":  winget install Microsoft.DotNet.DesktopRuntime.10

.EXAMPLE
    .\scripts\Build-VailITTopDisk.ps1
.EXAMPLE
    .\scripts\Build-VailITTopDisk.ps1 -Edition Net10 -FrameworkDependent
#>
[CmdletBinding()]
param(
    [ValidateSet('Net10', 'Net48', 'Both')]
    [string]$Edition = 'Both',
    [switch]$FrameworkDependent
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'publish'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if ($Edition -in 'Net10', 'Both') {
    $out = Join-Path $publish 'Net10'
    Write-Host "Building .NET 10 edition -> $out" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }

    $project = Join-Path $root 'src\VailITTopDisk.Net10\VailITTopDisk.Net10.csproj'
    if ($FrameworkDependent) {
        # Small exe + dll that run on the installed .NET 10 Desktop Runtime.
        dotnet publish $project -c Release -r win-x64 --self-contained false -p:DebugType=none -o $out
    }
    else {
        # One VailITTopDisk.exe with the .NET runtime inside (compressed).
        dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
    }
    if ($LASTEXITCODE -ne 0) { throw ".NET 10 build failed." }
}

if ($Edition -in 'Net48', 'Both') {
    $out = Join-Path $publish 'Net48'
    Write-Host "Building .NET Framework 4.8 edition -> $out" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }

    dotnet build (Join-Path $root 'src\VailITTopDisk.Net48\VailITTopDisk.Net48.csproj') `
        -c Release -p:DebugType=none -o $out
    if ($LASTEXITCODE -ne 0) { throw ".NET Framework 4.8 build failed." }
}

Write-Host ""
Write-Host "Done. Run publish\Net10\VailITTopDisk.exe or publish\Net48\VailITTopDisk.exe." -ForegroundColor Green
Write-Host "Nothing is installed: no service, no scheduled task, no registry entries."
Write-Host "For portable use (e.g. a USB stick), put an empty VailITTopDisk.settings.json next to the exe."
