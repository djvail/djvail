<#
.SYNOPSIS
    Builds VailITNetInfo into the "publish" folder.

.DESCRIPTION
    publish\Net10                .NET 10 edition, one small VailITNetInfo.exe (under 1 MB).
                                 Needs the ".NET Desktop Runtime 10" on the computer:
                                 winget install Microsoft.DotNet.DesktopRuntime.10
    publish\Net10-SelfContained  .NET 10 edition with the runtime inside the .exe (about 50 MB).
                                 Needs nothing installed.
    publish\Net48                .NET Framework 4.8 edition: VailITNetInfo.exe + VailITNetInfo.exe.config
                                 (about 130 KB). Uses the .NET Framework built into Windows.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10
    (Visual Studio 2026, or 2022 17.14+, includes it.) The SDK also builds the 4.8 edition.

.PARAMETER Edition
    Net10, Net10-SelfContained, Net48 or All (default).

.EXAMPLE
    .\scripts\Build-VailITNetInfo.ps1
.EXAMPLE
    .\scripts\Build-VailITNetInfo.ps1 -Edition Net48
#>
[CmdletBinding()]
param(
    [ValidateSet('Net10', 'Net10-SelfContained', 'Net48', 'All')]
    [string]$Edition = 'All'
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'publish'
$net10 = Join-Path $root 'src\VailITNetInfo.Net10\VailITNetInfo.Net10.csproj'
$net48 = Join-Path $root 'src\VailITNetInfo.Net48\VailITNetInfo.Net48.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

function Step([string]$name, [scriptblock]$build) {
    $out = Join-Path $publish $name
    Write-Host "Building $name -> $out" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & $build $out
    if ($LASTEXITCODE -ne 0) { throw "$name build failed." }
}

if ($Edition -in 'Net10', 'All') {
    # Framework-dependent single file: just our code (and System.Management) in one .exe.
    Step 'Net10' { param($out) dotnet publish $net10 -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -o $out }
}
if ($Edition -in 'Net10-SelfContained', 'All') {
    # The .NET runtime and Windows Forms inside the .exe, compressed.
    Step 'Net10-SelfContained' { param($out) dotnet publish $net10 -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $out }
}
if ($Edition -in 'Net48', 'All') {
    Step 'Net48' { param($out) dotnet build $net48 -c Release -p:DebugType=none -o $out }
}

Write-Host ""
Write-Host "Done. Run publish\<edition>\VailITNetInfo.exe, or install it with (as Administrator):" -ForegroundColor Green
Write-Host "  .\scripts\Install-VailITNetInfo.ps1 -Edition Net48 -CreateTask -ReportPath \\server\share\network"
