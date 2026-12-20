<#
.SYNOPSIS
    Builds VailITSystemAudit into the "publish" folder, ready to install.

.DESCRIPTION
    Default: one self-contained VailITSystemAudit.exe (the .NET 10 runtime is inside it, so the server
    needs nothing installed) plus appsettings.json.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10

.PARAMETER FrameworkDependent
    Build WITHOUT the runtime inside (a much smaller folder of DLLs). The server then needs the
    ".NET 10 Runtime" installed:  winget install Microsoft.DotNet.Runtime.10

.PARAMETER SkipTests
    Don't run the unit tests before publishing.

.EXAMPLE
    .\scripts\Build-VailITSystemAudit.ps1
#>
[CmdletBinding()]
param(
    [switch]$FrameworkDependent,
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$out = Join-Path $root 'publish'
$project = Join-Path $root 'src\VailITSystemAudit\VailITSystemAudit.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if (-not $SkipTests) {
    Write-Host "Running unit tests..." -ForegroundColor Cyan
    dotnet test (Join-Path $root 'tests\VailITSystemAudit.Tests\VailITSystemAudit.Tests.csproj') -c Release
    if ($LASTEXITCODE -ne 0) { throw "Unit tests failed." }
}

Write-Host "Publishing -> $out" -ForegroundColor Cyan
if (Test-Path $out) { Remove-Item $out -Recurse -Force }
if ($FrameworkDependent) {
    dotnet publish $project -c Release -r win-x64 --self-contained false -p:DebugType=none -o $out
}
else {
    dotnet publish $project -c Release -r win-x64 --self-contained true -p:PublishSingleFile=true `
        -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $out
}
if ($LASTEXITCODE -ne 0) { throw "Build failed." }

Write-Host ""
Write-Host "Done. Install with (as Administrator):" -ForegroundColor Green
Write-Host "  .\scripts\Install-VailITSystemAudit.ps1 -ConfigureAuditPolicy"
