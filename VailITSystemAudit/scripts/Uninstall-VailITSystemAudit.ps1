<#
.SYNOPSIS
    Removes the VailITSystemAudit Windows service.

.DESCRIPTION
    Stops and deletes the service. By default the program files, data and reports are left in place,
    so a reinstall keeps the history. Add -RemoveFiles and/or -RemoveData to delete them too.
    Audit policy settings are not changed.

.EXAMPLE
    .\Uninstall-VailITSystemAudit.ps1
.EXAMPLE
    .\Uninstall-VailITSystemAudit.ps1 -RemoveFiles -RemoveData
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [string]$InstallPath,
    [string]$DataFolder = "$env:ProgramData\VailITSystemAudit",
    [switch]$RemoveFiles,
    [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'VailITSystemAudit'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script from an elevated PowerShell (Run as Administrator)."
}

$service = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'" -ErrorAction SilentlyContinue
if (-not $service) {
    Write-Warning "Service '$ServiceName' is not installed."
}
else {
    if (-not $InstallPath) { $InstallPath = Split-Path -Parent ($service.PathName.Trim('"')) }
    if ($service.State -ne 'Stopped') {
        Write-Host "Stopping service..."
        Stop-Service -Name $ServiceName -Force
        (Get-Service -Name $ServiceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
    }
    & sc.exe delete $ServiceName | Out-Null
    Write-Host "Service removed." -ForegroundColor Green
}

if ($RemoveFiles -and $InstallPath -and (Test-Path $InstallPath)) {
    if ($PSCmdlet.ShouldProcess($InstallPath, 'Delete program folder')) {
        Remove-Item $InstallPath -Recurse -Force
        Write-Host "Deleted $InstallPath"
    }
}
if ($RemoveData -and (Test-Path $DataFolder)) {
    if ($PSCmdlet.ShouldProcess($DataFolder, 'Delete data, daily logs and reports')) {
        Remove-Item $DataFolder -Recurse -Force
        Write-Host "Deleted $DataFolder"
    }
}
if ([System.Diagnostics.EventLog]::SourceExists($ServiceName) -and $RemoveFiles) {
    [System.Diagnostics.EventLog]::DeleteEventSource($ServiceName)
}
