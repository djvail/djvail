<#
.SYNOPSIS
    Installs (or upgrades) VailITTopUsage for the current Windows user.

.DESCRIPTION
    1. Closes VailITTopUsage if it is running (upgrade).
    2. Copies the program to %LocalAppData%\Programs\VailITTopUsage (no administrator rights needed).
       Your settings and history are kept: they live in %LocalAppData%\VailITTopUsage, not here.
    3. Adds a Start menu shortcut.
    4. Starts it. "Start with Windows" is a setting inside the app (on by default).

    If scripts are blocked:  Set-ExecutionPolicy -Scope Process Bypass

.PARAMETER SourcePath
    Folder containing the built program. Default: ..\publish next to this script.

.PARAMETER InstallPath
    Where to install. Default: %LocalAppData%\Programs\VailITTopUsage.
    Use e.g. "C:\Program Files\VailITTopUsage" for all users (run PowerShell as Administrator);
    each user still gets their own settings, history and reports.

.PARAMETER DesktopShortcut
    Also put a shortcut on the desktop.

.EXAMPLE
    .\scripts\Install-VailITTopUsage.ps1
.EXAMPLE
    .\scripts\Install-VailITTopUsage.ps1 -InstallPath "C:\Program Files\VailITTopUsage" -DesktopShortcut
#>
[CmdletBinding()]
param(
    [string]$SourcePath,
    [string]$InstallPath = "$env:LOCALAPPDATA\Programs\VailITTopUsage",
    [switch]$DesktopShortcut,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
if (-not $SourcePath) { $SourcePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'publish' }
if (-not (Test-Path (Join-Path $SourcePath 'VailITTopUsage.exe'))) {
    throw "VailITTopUsage.exe not found in '$SourcePath'. Build first (scripts\Build-VailITTopUsage.ps1) or pass -SourcePath."
}

# 1. Close a running copy (it saves the current minute of history as it exits).
$running = Get-Process VailITTopUsage -ErrorAction SilentlyContinue
if ($running) {
    Write-Host "Closing the running VailITTopUsage..."
    $running | ForEach-Object { $_.CloseMainWindow() | Out-Null }
    Start-Sleep -Seconds 2
    Get-Process VailITTopUsage -ErrorAction SilentlyContinue | Stop-Process -Force
}

# 2. Copy (settings.json is only copied if the package has one AND none is installed yet).
Write-Host "Installing to $InstallPath"
New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
Get-ChildItem $SourcePath | Where-Object { $_.Name -ne 'settings.json' -or -not (Test-Path (Join-Path $InstallPath 'settings.json')) } |
    Copy-Item -Destination $InstallPath -Recurse -Force
$exe = Join-Path $InstallPath 'VailITTopUsage.exe'

# 3. Shortcuts
$shell = New-Object -ComObject WScript.Shell
function New-Shortcut($path) {
    $s = $shell.CreateShortcut($path)
    $s.TargetPath = $exe
    $s.WorkingDirectory = $InstallPath
    $s.Description = 'VailITTopUsage - see which apps use your PC''s resources'
    $s.Save()
}
New-Shortcut (Join-Path ([Environment]::GetFolderPath('Programs')) 'VailITTopUsage.lnk')
if ($DesktopShortcut) { New-Shortcut (Join-Path ([Environment]::GetFolderPath('Desktop')) 'VailITTopUsage.lnk') }

# 4. Start
if (-not $NoStart) { Start-Process $exe }
Write-Host "VailITTopUsage installed. Look for its icon in the notification area (system tray)." -ForegroundColor Green
