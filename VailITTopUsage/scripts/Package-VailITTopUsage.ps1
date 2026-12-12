<#
.SYNOPSIS
    Builds the downloadable release zips into the "dist" folder.

.DESCRIPTION
    Creates, for the version in src\VailITTopUsage\VailITTopUsage.csproj:
      VailITTopUsage-<ver>-win-x64.zip                       self-contained, nothing to install (most PCs)
      VailITTopUsage-<ver>-win-x64-framework-dependent.zip   smaller; needs the .NET 10 Desktop Runtime
      VailITTopUsage-<ver>-win-arm64.zip                     self-contained, Windows on ARM
      SHA256SUMS.txt                                         checksums of the zips

    Each zip has the same layout as this folder (publish\, scripts\, docs\, samples\, README.md)
    plus INSTALL.txt, so scripts\Install-VailITTopUsage.ps1 works straight from the extracted zip.

    Requires the .NET 10 SDK:  winget install Microsoft.DotNet.SDK.10

.EXAMPLE
    .\scripts\Package-VailITTopUsage.ps1
#>
[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$project = Join-Path $root 'src\VailITTopUsage\VailITTopUsage.csproj'
$version = ([xml](Get-Content $project)).Project.PropertyGroup.Version | Where-Object { $_ } | Select-Object -First 1
$dist = Join-Path $root 'dist'
$stage = Join-Path $dist 'stage'
if (Test-Path $dist) { Remove-Item $dist -Recurse -Force }
New-Item -ItemType Directory -Force -Path $stage | Out-Null

$variants = @(
    @{ Name = 'win-x64';                      Rid = 'win-x64';   SelfContained = $true;  Note = '' },
    @{ Name = 'win-x64-framework-dependent'; Rid = 'win-x64';   SelfContained = $false;
       Note = "THIS PACKAGE NEEDS THE .NET 10 DESKTOP RUNTIME. If it is not installed, run:`r`n    winget install Microsoft.DotNet.DesktopRuntime.10`r`n(or use the standard win-x64 package, which needs nothing installed)`r`n" },
    @{ Name = 'win-arm64';                   Rid = 'win-arm64'; SelfContained = $true;
       Note = "This package is for Windows on ARM PCs (e.g. Snapdragon laptops). For ordinary Intel/AMD PCs use the win-x64 package.`r`n" }
)

foreach ($v in $variants) {
    $name = "VailITTopUsage-$version-$($v.Name)"
    $dir = Join-Path $stage $name
    $pub = Join-Path $dir 'publish'
    Write-Host "Building $name" -ForegroundColor Cyan

    if ($v.SelfContained) {
        dotnet publish $project -c Release -r $v.Rid --self-contained true -p:PublishSingleFile=true `
            -p:EnableCompressionInSingleFile=true -p:DebugType=none -o $pub
    }
    else {
        dotnet publish $project -c Release -r $v.Rid --self-contained false -p:DebugType=none -o $pub
    }
    if ($LASTEXITCODE -ne 0) { throw "Build of $name failed." }

    foreach ($item in 'scripts', 'docs', 'samples', 'README.md') {
        Copy-Item (Join-Path $root $item) $dir -Recurse
    }
    Remove-Item (Join-Path $dir 'scripts\Build-VailITTopUsage.ps1'), (Join-Path $dir 'scripts\Package-VailITTopUsage.ps1')

    @"
VailITTopUsage $version ($($v.Name))
=======================================
A lightweight tray app that shows which apps use your PC's CPU, memory, disk and network,
with HTML/PDF/CSV reports. Full guide: README.md and the docs folder.
$($v.Note)
INSTALL (for the current user, no administrator rights needed)
  1. Extract this zip to a folder.
  2. Open PowerShell in that folder and run:
       Get-ChildItem -Recurse | Unblock-File
       Set-ExecutionPolicy -Scope Process Bypass
       .\scripts\Install-VailITTopUsage.ps1
  It installs to %LocalAppData%\Programs\VailITTopUsage, adds a Start menu shortcut and starts in
  the system tray (look under the ^ arrow on the taskbar).

OR JUST RUN IT
  Double-click publish\VailITTopUsage.exe. Keep the other files in publish\ next to it.

FIRST RUN
  The program is not code-signed, so Windows SmartScreen may say "Windows protected your PC".
  Click "More info" > "Run anyway".

TRY THE REPORTS STRAIGHT AWAY (simulated data, kept in a separate folder)
  publish\VailITTopUsage.exe demo C:\Temp\TopUsageDemo
  Example reports are also in the samples folder.

UNINSTALL
  .\scripts\Uninstall-VailITTopUsage.ps1             (keeps your history and reports)
  .\scripts\Uninstall-VailITTopUsage.ps1 -RemoveData (removes them too)
"@ | Set-Content (Join-Path $dir 'INSTALL.txt') -Encoding utf8

    Compress-Archive -Path $dir -DestinationPath (Join-Path $dist "$name.zip") -CompressionLevel Optimal
}

Get-ChildItem $dist -Filter *.zip | ForEach-Object {
    "{0}  {1}" -f (Get-FileHash $_.FullName -Algorithm SHA256).Hash.ToLowerInvariant(), $_.Name
} | Set-Content (Join-Path $dist 'SHA256SUMS.txt') -Encoding ascii
Remove-Item $stage -Recurse -Force

Write-Host ""
Write-Host "Packages in $dist :" -ForegroundColor Green
Get-ChildItem $dist | Format-Table Name, @{ n = 'MB'; e = { [math]::Round($_.Length / 1MB, 1) } } -AutoSize
