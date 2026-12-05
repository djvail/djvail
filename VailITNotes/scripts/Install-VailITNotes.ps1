<#
.SYNOPSIS
    Installs VailITNotes for the current Windows user (no administrator rights needed).

.DESCRIPTION
    Copies the "publish" folder to %LOCALAPPDATA%\Programs\VailITNotes and adds a Start menu
    shortcut. Your notes are NOT stored there: they live in %APPDATA%\VailITNotes and are kept
    when you reinstall or uninstall.

    Build first with .\scripts\Build-VailITNotes.ps1 (or use a ready-built "publish" folder).

.PARAMETER StartWithWindows
    Also start VailITNotes when you sign in to Windows.

.PARAMETER DesktopShortcut
    Also put a shortcut on the desktop.

.EXAMPLE
    .\scripts\Install-VailITNotes.ps1 -DesktopShortcut
#>
[CmdletBinding()]
param(
    [switch]$StartWithWindows,
    [switch]$DesktopShortcut
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
$source = Join-Path $root 'publish'
$target = Join-Path $env:LOCALAPPDATA 'Programs\VailITNotes'
$exe = Join-Path $target 'VailITNotes.exe'

if (-not (Test-Path (Join-Path $source 'VailITNotes.exe'))) {
    throw "No build found in $source. Run .\scripts\Build-VailITNotes.ps1 first."
}

$running = Get-Process VailITNotes -ErrorAction SilentlyContinue
if ($running) {
    throw "VailITNotes is running. Close it (File > Exit) and run this again."
}

Write-Host "Installing to $target" -ForegroundColor Cyan
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
New-Item -ItemType Directory -Path $target | Out-Null
Copy-Item (Join-Path $source '*') $target -Recurse

function New-Shortcut([string]$path) {
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($path)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $target
    $link.Description = 'VailITNotes - encrypted notes'
    $link.Save()
}

$programs = [Environment]::GetFolderPath('Programs')
New-Shortcut (Join-Path $programs 'VailITNotes.lnk')
Write-Host "Added Start menu shortcut."

if ($DesktopShortcut) {
    New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'VailITNotes.lnk')
    Write-Host "Added desktop shortcut."
}
if ($StartWithWindows) {
    New-Shortcut (Join-Path ([Environment]::GetFolderPath('Startup')) 'VailITNotes.lnk')
    Write-Host "VailITNotes will start when you sign in."
}

Write-Host ""
Write-Host "Done. Start VailITNotes from the Start menu, or press Ctrl+Alt+N once it is running." -ForegroundColor Green
