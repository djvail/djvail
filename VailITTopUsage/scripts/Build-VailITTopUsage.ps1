<#
.SYNOPSIS
    Builds VailITTopUsage into the "publish" folder, ready to install.

.DESCRIPTION
    Default: self-contained. One VailITTopUsage.exe with the .NET runtime inside, plus four native DLLs
    (SQLite and the PDF engine), about 66 MB on disk in total. Nothing else needs to be installed.

    -FrameworkDependent: a folder of about 22 MB that needs the .NET 10 Desktop Runtime installed:
        winget install Microsoft.DotNet.DesktopRuntime.10
    The memory and CPU used while running are the same either way.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10
    (Visual Studio 2022 17.14+/2026 includes it.)

.PARAMETER Runtime
    win-x64 (default) or win-arm64.

.PARAMETER RunTests
    Run the unit tests before building.

.EXAMPLE
    .\scripts\Build-VailITTopUsage.ps1
.EXAMPLE
    .\scripts\Build-VailITTopUsage.ps1 -FrameworkDependent -RunTests
#>
[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [ValidateSet('win-x64', 'win-arm64')]
    [string]$Runtime = 'win-x64',
    [switch]$RunTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'publish'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if ($RunTests) {
    Write-Host "Running tests..." -ForegroundColor Cyan
    dotnet test (Join-Path $root 'tests\VailITTopUsage.Tests\VailITTopUsage.Tests.csproj')
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

Write-Host "Building VailITTopUsage ($Runtime) -> $out" -ForegroundColor Cyan
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
$project = Join-Path $root 'src\VailITTopUsage\VailITTopUsage.csproj'

if ($FrameworkDependent) {
    dotnet publish $project -c Release -r $Runtime --self-contained false -p:DebugType=none -o $out
}
else {
    dotnet publish $project -c Release -r $Runtime --self-contained true -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $out
}
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

Write-Host ""
Write-Host "Done. Install for the current user with:" -ForegroundColor Green
Write-Host "  .\scripts\Install-VailITTopUsage.ps1"
Write-Host "Or just run publish\VailITTopUsage.exe from where it is."
