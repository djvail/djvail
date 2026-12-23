<#
.SYNOPSIS
    Installs (or upgrades) the VailITQuickDeploy service on THIS computer.

.DESCRIPTION
    Copies the service files to C:\Program Files\VailITQuickDeploy, registers and starts the service,
    and optionally stores the configuration password and copies a configuration file.
    Run in an elevated PowerShell. To install on many servers at once use the Manager, or
    Deploy-VailITQuickDeploy.ps1.

.PARAMETER Source
    Folder with VailITQuickDeploy.exe. Default: ..\Service next to this script (the downloaded package),
    or publish\Net10\Service / publish\Net48\Service after a build.

.PARAMETER ConfigFile
    An encrypted .vqd configuration to install.

.PARAMETER SetPassword
    Prompt for the configuration password and store it on this computer.

.EXAMPLE
    .\Install-VailITQuickDeploy.ps1 -ConfigFile .\config.vqd -SetPassword
#>
[CmdletBinding()]
param(
    [string] $Source,
    [string] $InstallFolder = 'C:\Program Files\VailITQuickDeploy',
    [string] $ConfigFile,
    [switch] $SetPassword
)
$ErrorActionPreference = 'Stop'
if (-not ([Security.Principal.WindowsPrincipal][Security.Principal.WindowsIdentity]::GetCurrent()).IsInRole('Administrators')) {
    throw 'Run this in an elevated PowerShell (Run as administrator).'
}

if (-not $Source) {
    $candidates = @((Join-Path $PSScriptRoot '..\Service'), (Join-Path $PSScriptRoot '..\publish\Net10\Service'), (Join-Path $PSScriptRoot '..\publish\Net48\Service'))
    $Source = $candidates | Where-Object { Test-Path (Join-Path $_ 'VailITQuickDeploy.exe') } | Select-Object -First 1
    if (-not $Source) { throw 'Service files not found. Use -Source, or build first (Build-VailITQuickDeploy.ps1).' }
}
$Source = (Resolve-Path $Source).Path
$exe = Join-Path $InstallFolder 'VailITQuickDeploy.exe'

$service = Get-Service VailITQuickDeploy -ErrorAction SilentlyContinue
if ($service -and $service.Status -ne 'Stopped') {
    Write-Host 'Stopping the service...'
    Stop-Service VailITQuickDeploy
    (Get-Service VailITQuickDeploy).WaitForStatus('Stopped', '00:01:30')
}

Write-Host "Copying $Source -> $InstallFolder"
New-Item -ItemType Directory -Force $InstallFolder | Out-Null
Copy-Item (Join-Path $Source '*') $InstallFolder -Recurse -Force

if (-not $service) {
    & $exe install
    if ($LASTEXITCODE -ne 0) { throw 'Service registration failed.' }
}

if ($ConfigFile) {
    New-Item -ItemType Directory -Force 'C:\ProgramData\VailITQuickDeploy' | Out-Null
    Copy-Item $ConfigFile 'C:\ProgramData\VailITQuickDeploy\config.vqd' -Force
    Write-Host "Configuration installed from $ConfigFile"
}
if ($SetPassword) { & $exe set-password }

& $exe start
& $exe status
