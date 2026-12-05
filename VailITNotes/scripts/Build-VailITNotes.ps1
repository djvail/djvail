<#
.SYNOPSIS
    Builds VailITNotes into the "publish" folder, ready to install or copy.

.DESCRIPTION
    Default: a small folder (about 3 MB) that runs on the ".NET 10 Desktop Runtime".
    If the PC does not have that runtime yet:  winget install Microsoft.DotNet.DesktopRuntime.10

    -SelfContained: one VailITNotes.exe (about 55 MB) with .NET inside, nothing else to install.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10
    (Visual Studio 2022 17.14+/2026 includes it.)

.PARAMETER SelfContained
    Put the .NET runtime inside a single VailITNotes.exe.

.PARAMETER RunTests
    Run the unit tests (encryption, vault, find/replace) before building.

.EXAMPLE
    .\scripts\Build-VailITNotes.ps1
.EXAMPLE
    .\scripts\Build-VailITNotes.ps1 -SelfContained -RunTests
#>
[CmdletBinding()]
param(
    [switch]$SelfContained,
    [switch]$RunTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'publish'
$project = Join-Path $root 'src\VailITNotes\VailITNotes.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if ($RunTests) {
    Write-Host "Running tests" -ForegroundColor Cyan
    dotnet test (Join-Path $root 'tests\VailITNotes.Core.Tests\VailITNotes.Core.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Write-Host "Building VailITNotes -> $out" -ForegroundColor Cyan
if (Test-Path $out) { Remove-Item $out -Recurse -Force }

# ReadyToRun pre-compiles the code so the app starts faster.
if ($SelfContained) {
    dotnet publish $project -c Release -r win-x64 --self-contained true `
        -p:PublishSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true `
        -p:EnableCompressionInSingleFile=true -p:PublishReadyToRun=true -p:DebugType=none -o $out
}
else {
    dotnet publish $project -c Release -r win-x64 --self-contained false `
        -p:PublishReadyToRun=true -p:DebugType=none -o $out
}
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

$size = (Get-ChildItem $out -Recurse | Measure-Object Length -Sum).Sum / 1MB
Write-Host ""
Write-Host ("Done: {0:N1} MB in {1}" -f $size, $out) -ForegroundColor Green
Write-Host "Run it now:   & '$out\VailITNotes.exe'"
Write-Host "Or install:   .\scripts\Install-VailITNotes.ps1"
