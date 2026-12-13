<#
.SYNOPSIS
    Builds the VailITNotes Sync Service into the "publish-sync" folder.

.DESCRIPTION
    Default: one VailITNotes.SyncService.exe with .NET inside (nothing else to install on the
    PC that runs the service), plus appsettings.json.

    -FrameworkDependent: a much smaller folder that needs the "ASP.NET Core Runtime 10":
    winget install Microsoft.DotNet.AspNetCore.10

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10

.PARAMETER FrameworkDependent
    Use the ASP.NET Core runtime installed on the PC instead of putting .NET inside the .exe.

.PARAMETER RunTests
    Run the unit tests (including the end-to-end sync tests) before building.

.EXAMPLE
    .\scripts\Build-VailITNotesSync.ps1
#>
[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [switch]$RunTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'publish-sync'
$project = Join-Path $root 'src\VailITNotes.SyncService\VailITNotes.SyncService.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if ($RunTests) {
    Write-Host "Running tests" -ForegroundColor Cyan
    dotnet test (Join-Path $root 'tests\VailITNotes.Core.Tests\VailITNotes.Core.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Write-Host "Building VailITNotes Sync Service -> $out" -ForegroundColor Cyan
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

if ($FrameworkDependent) {
    dotnet publish $project -c Release -r win-x64 --self-contained false `
        -p:PublishReadyToRun=true -p:DebugType=none -o $out
}
else {
    dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
}
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

$size = (Get-ChildItem $out -Recurse | Measure-Object Length -Sum).Sum / 1MB
Write-Host ""
Write-Host ("Done: {0:N1} MB in {1}" -f $size, $out) -ForegroundColor Green
Write-Host "Try it in this window:  & '$out\VailITNotes.SyncService.exe'   (Ctrl+C stops it)"
Write-Host "Or install the service (as administrator):  .\scripts\Install-VailITNotesSync.ps1"
