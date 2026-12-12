<#
.SYNOPSIS
    Removes VailITTopUsage for the current user.

.DESCRIPTION
    Closes the app, removes "Start with Windows" (registry value and, if present, the scheduled task),
    the Start menu/desktop shortcuts and the program files.
    Settings, history and reports in %LocalAppData%\VailITTopUsage are KEPT unless -RemoveData is given.

.PARAMETER InstallPath
    Where it was installed. Default: %LocalAppData%\Programs\VailITTopUsage.

.PARAMETER RemoveData
    Also delete settings, history database, reports and logs.

.EXAMPLE
    .\scripts\Uninstall-VailITTopUsage.ps1
.EXAMPLE
    .\scripts\Uninstall-VailITTopUsage.ps1 -RemoveData
#>
[CmdletBinding()]
param(
    [string]$InstallPath = "$env:LOCALAPPDATA\Programs\VailITTopUsage",
    [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'

Get-Process VailITTopUsage -ErrorAction SilentlyContinue | ForEach-Object {
    Write-Host "Closing VailITTopUsage..."
    $_.CloseMainWindow() | Out-Null
    Start-Sleep -Seconds 2
}
Get-Process VailITTopUsage -ErrorAction SilentlyContinue | Stop-Process -Force

Remove-ItemProperty -Path 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -Name 'VailITTopUsage' -ErrorAction SilentlyContinue
schtasks.exe /Query /TN VailITTopUsage *> $null
if ($LASTEXITCODE -eq 0) {
    schtasks.exe /Delete /F /TN VailITTopUsage *> $null
    if ($LASTEXITCODE -ne 0) { Write-Warning "The 'VailITTopUsage' scheduled task could not be removed. Run this script as Administrator to remove it." }
}

foreach ($lnk in @(
        (Join-Path ([Environment]::GetFolderPath('Programs')) 'VailITTopUsage.lnk'),
        (Join-Path ([Environment]::GetFolderPath('Desktop')) 'VailITTopUsage.lnk'))) {
    Remove-Item $lnk -ErrorAction SilentlyContinue
}

if (Test-Path $InstallPath) {
    Remove-Item $InstallPath -Recurse -Force
    Write-Host "Removed $InstallPath"
}

$data = Join-Path $env:LOCALAPPDATA 'VailITTopUsage'
if ($RemoveData) {
    Remove-Item $data -Recurse -Force -ErrorAction SilentlyContinue
    Write-Host "Removed settings, history and reports ($data)."
}
elseif (Test-Path $data) {
    Write-Host "Kept your settings, history and reports in $data (use -RemoveData to delete them)."
}
Write-Host "VailITTopUsage removed." -ForegroundColor Green
