<#
.SYNOPSIS
    Removes the VailITNetInfo scheduled task, program folder and Start menu shortcut.

.DESCRIPTION
    Saved reports are kept. Add -RemoveData to also delete C:\ProgramData\VailITNetInfo
    (the default report folder and the run log). Reports saved elsewhere, such as on a
    network share, are never touched.

    Run from an elevated PowerShell ("Run as Administrator").

.EXAMPLE
    .\Uninstall-VailITNetInfo.ps1
.EXAMPLE
    .\Uninstall-VailITNetInfo.ps1 -RemoveData
#>
[CmdletBinding()]
param(
    [string]$InstallPath = "$env:ProgramFiles\VailITNetInfo",
    [string]$TaskName = 'VailITNetInfo',
    [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script from an elevated PowerShell (Run as Administrator)."
}

& schtasks.exe /Query /TN $TaskName 2>$null | Out-Null
if ($LASTEXITCODE -eq 0) {
    & schtasks.exe /Delete /TN $TaskName /F | Out-Null
    Write-Host "Scheduled task '$TaskName' removed."
}

$lnk = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\VailITNetInfo.lnk'
if (Test-Path $lnk) { Remove-Item $lnk -Force }

if (Test-Path $InstallPath) {
    Remove-Item $InstallPath -Recurse -Force
    Write-Host "Removed $InstallPath"
}

if ($RemoveData) {
    $data = Join-Path $env:ProgramData 'VailITNetInfo'
    if (Test-Path $data) { Remove-Item $data -Recurse -Force; Write-Host "Removed $data" }
}
Write-Host "VailITNetInfo has been removed." -ForegroundColor Green
