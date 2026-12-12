<#
.SYNOPSIS
    Copies a built edition of VailITVoice to your user profile and adds Start menu (and optional desktop) shortcuts.

.DESCRIPTION
    Installs per-user (no Administrator rights needed) to %LOCALAPPDATA%\Programs\VailITVoice.
    Your data (encrypted database + speech models) lives in %LOCALAPPDATA%\VailITVoice and is never touched by
    installing or uninstalling.

.EXAMPLE
    .\scripts\Install-VailITVoice.ps1 -Edition Net10 -DesktopShortcut
#>
[CmdletBinding()]
param(
    [ValidateSet('Net10', 'Net48')]
    [string]$Edition = 'Net10',
    [switch]$DesktopShortcut,
    [switch]$StartWithWindows
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root "publish\$Edition"
if (-not (Test-Path (Join-Path $source 'VailITVoice.exe'))) {
    throw "Build first: .\scripts\Build-VailITVoice.ps1 -Edition $Edition"
}

if ($Edition -eq 'Net10' -and -not (Test-Path (Join-Path $source 'PresentationNative_cor3.dll'))) {
    $runtimes = & dotnet --list-runtimes 2>$null
    if (-not ($runtimes -match 'Microsoft.WindowsDesktop.App 10\.')) {
        Write-Warning "The .NET 10 Desktop Runtime was not found. Install it with: winget install Microsoft.DotNet.DesktopRuntime.10"
    }
}

$target = Join-Path $env:LOCALAPPDATA 'Programs\VailITVoice'
Get-Process VailITVoice -ErrorAction SilentlyContinue | Stop-Process -Force
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item -Path (Join-Path $source '*') -Destination $target -Recurse
Set-Content -Path (Join-Path $target 'edition.txt') -Value $Edition

$exe = Join-Path $target 'VailITVoice.exe'
$shell = New-Object -ComObject WScript.Shell
function New-Shortcut($path) {
    $lnk = $shell.CreateShortcut($path)
    $lnk.TargetPath = $exe
    $lnk.WorkingDirectory = $target
    $lnk.Description = 'VailITVoice - private, offline transcription'
    $lnk.Save()
}
New-Shortcut (Join-Path ([Environment]::GetFolderPath('Programs')) 'VailITVoice.lnk')
if ($DesktopShortcut) { New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'VailITVoice.lnk') }
if ($StartWithWindows) { New-Shortcut (Join-Path ([Environment]::GetFolderPath('Startup')) 'VailITVoice.lnk') }

Write-Host "Installed VailITVoice ($Edition) to $target" -ForegroundColor Green
Write-Host "Start it from the Start menu, or run: $exe"
