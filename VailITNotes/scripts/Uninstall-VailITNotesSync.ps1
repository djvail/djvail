<#
.SYNOPSIS
    Removes the VailITNotes Sync Service. Run as administrator.

.DESCRIPTION
    Stops and removes the Windows service, its firewall rule and its program folder.
    The data folder (C:\ProgramData\VailITNotesSync: the encrypted notes, certificate and
    settings of the sync service) is kept unless you add -RemoveData.

    Your PCs keep all their notes either way. They just stop syncing.

.PARAMETER RemoveData
    Also delete the data folder. Reinstalling then starts a new, empty sync service with a
    new certificate: every PC must connect again.

.EXAMPLE
    .\scripts\Uninstall-VailITNotesSync.ps1
#>
[CmdletBinding()]
param(
    [switch]$RemoveData
)

$ErrorActionPreference = 'Stop'
$serviceName = 'VailITNotesSync'
$target = Join-Path $env:ProgramFiles 'VailITNotes Sync'
$data = Join-Path $env:ProgramData 'VailITNotesSync'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this from PowerShell opened with 'Run as administrator'."
}

$svc = Get-Service $serviceName -ErrorAction SilentlyContinue
if ($svc) {
    if ($svc.Status -ne 'Stopped') {
        Write-Host "Stopping the service" -ForegroundColor Cyan
        Stop-Service $serviceName -Force
        $svc.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
    }
    Write-Host "Removing the service" -ForegroundColor Cyan
    & sc.exe delete $serviceName | Out-Null
}

Get-NetFirewallRule -DisplayName 'VailITNotes Sync Service' -ErrorAction SilentlyContinue | Remove-NetFirewallRule

if (Test-Path $target) {
    Write-Host "Removing $target" -ForegroundColor Cyan
    Remove-Item $target -Recurse -Force
}

if ($RemoveData -and (Test-Path $data)) {
    Write-Host "Removing the data folder $data" -ForegroundColor Cyan
    Remove-Item $data -Recurse -Force
}

Write-Host ""
Write-Host "VailITNotes Sync Service removed." -ForegroundColor Green
if (-not $RemoveData -and (Test-Path $data)) {
    Write-Host "The encrypted sync data was kept in $data (reinstalling picks it up again)."
}
