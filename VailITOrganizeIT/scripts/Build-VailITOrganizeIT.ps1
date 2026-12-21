<#
.SYNOPSIS
    Builds VailITOrganizeIT into the "publish" folder, after running the tests.

.DESCRIPTION
    publish\Net10                One small VailITOrganizeIT.exe (under 1 MB).
                                 Needs the ".NET Desktop Runtime 10" on the computer:
                                 winget install Microsoft.DotNet.DesktopRuntime.10
    publish\Net10-SelfContained  The .NET runtime inside the .exe (about 50 MB). Needs nothing installed.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10

.PARAMETER Edition
    Net10, Net10-SelfContained or All (default).

.PARAMETER SkipTests
    Don't run the unit tests first.

.EXAMPLE
    .\scripts\Build-VailITOrganizeIT.ps1
#>
[CmdletBinding()]
param(
    [ValidateSet('Net10', 'Net10-SelfContained', 'All')]
    [string]$Edition = 'All',
    [switch]$SkipTests
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$publish = Join-Path $root 'publish'
$app = Join-Path $root 'src\VailITOrganizeIT\VailITOrganizeIT.csproj'
$tests = Join-Path $root 'tests\VailITOrganizeIT.Tests\VailITOrganizeIT.Tests.csproj'

if (-not (Get-Command dotnet -ErrorAction SilentlyContinue)) {
    throw "The 'dotnet' command was not found. Install the .NET 10 SDK: winget install Microsoft.DotNet.SDK.10"
}

if (-not $SkipTests) {
    Write-Host "Running tests" -ForegroundColor Cyan
    dotnet test $tests -c Release --nologo
    if ($LASTEXITCODE -ne 0) { throw "Tests failed." }
}

function Step([string]$name, [scriptblock]$build) {
    $out = Join-Path $publish $name
    Write-Host "Building $name -> $out" -ForegroundColor Cyan
    if (Test-Path $out) { Remove-Item $out -Recurse -Force }
    & $build $out
    if ($LASTEXITCODE -ne 0) { throw "$name build failed." }
}

if ($Edition -in 'Net10', 'All') {
    Step 'Net10' { param($out) dotnet publish $app -c Release -r win-x64 -p:SelfContained=false -p:PublishSingleFile=true -p:DebugType=none -o $out }
}
if ($Edition -in 'Net10-SelfContained', 'All') {
    Step 'Net10-SelfContained' { param($out) dotnet publish $app -c Release -r win-x64 -p:SelfContained=true -p:PublishSingleFile=true `
        -p:EnableCompressionInSingleFile=true -p:IncludeNativeLibrariesForSelfExtract=true -p:DebugType=none -o $out }
}

Write-Host ""
Write-Host "Done. Run publish\<edition>\VailITOrganizeIT.exe" -ForegroundColor Green
