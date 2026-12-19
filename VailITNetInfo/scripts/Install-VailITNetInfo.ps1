<#
.SYNOPSIS
    Copies VailITNetInfo to Program Files and (optionally) creates the scheduled task.

.DESCRIPTION
    1. Copies VailITNetInfo.exe (and its .config for the 4.8 edition) to the install folder.
       Scheduled tasks should run the program from a fixed, protected place like this,
       not from a Downloads folder.
    2. With -CreateTask, runs  VailITNetInfo.exe /task:create ...  with the options below.
    3. With -Shortcut, adds a Start menu shortcut for everyone.

    Run from an elevated PowerShell ("Run as Administrator").
    If scripts are blocked:  Set-ExecutionPolicy -Scope Process Bypass

.PARAMETER Edition
    Net10, Net10-SelfContained or Net48 - which build to install.

.PARAMETER SourcePath
    Folder containing the built program. Default: ..\publish\<Edition> next to this script,
    or the folder this script is in if VailITNetInfo.exe is there.

.PARAMETER ReportPath
    Where the task saves reports: a local folder or \\server\share\folder.
    Default: C:\ProgramData\VailITNetInfo\Reports

.PARAMETER Format
    txt, json, html or all (comma separated). Default: txt,html

.PARAMETER Schedule
    Default: daily,startup,networkchange   (also: weekly, hourly, interval, logon)

.PARAMETER Time
    Time of day for daily/weekly runs. Default 08:00

.PARAMETER RunAs
    SYSTEM (default), user, or DOMAIN\name (you will be asked for its password).

.EXAMPLE
    .\Install-VailITNetInfo.ps1 -Edition Net48 -CreateTask
.EXAMPLE
    .\Install-VailITNetInfo.ps1 -Edition Net10 -CreateTask -ReportPath \\fileserver\it\network -Format all -Shortcut
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory)]
    [ValidateSet('Net10', 'Net10-SelfContained', 'Net48')]
    [string]$Edition,
    [string]$SourcePath,
    [string]$InstallPath = "$env:ProgramFiles\VailITNetInfo",
    [switch]$CreateTask,
    [string]$ReportPath,
    [string]$Format = 'txt,html',
    [string]$Schedule = 'daily,startup,networkchange',
    [string]$Time = '08:00',
    [string]$RunAs = 'SYSTEM',
    [switch]$Shortcut
)

$ErrorActionPreference = 'Stop'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script from an elevated PowerShell (Run as Administrator)."
}

if (-not $SourcePath) {
    $SourcePath = if (Test-Path (Join-Path $PSScriptRoot 'VailITNetInfo.exe')) { $PSScriptRoot }
                  else { Join-Path (Split-Path -Parent $PSScriptRoot) "publish\$Edition" }
}
$source = Join-Path $SourcePath 'VailITNetInfo.exe'
if (-not (Test-Path $source)) {
    throw "VailITNetInfo.exe not found in '$SourcePath'. Build first (scripts\Build-VailITNetInfo.ps1) or pass -SourcePath."
}

# 1. Copy. Unblock removes the "downloaded from the internet" mark.
New-Item -ItemType Directory -Force -Path $InstallPath | Out-Null
Copy-Item $source $InstallPath -Force
$config = Join-Path $SourcePath 'VailITNetInfo.exe.config'
if (Test-Path $config) { Copy-Item $config $InstallPath -Force }
Get-ChildItem $InstallPath | Unblock-File
$exe = Join-Path $InstallPath 'VailITNetInfo.exe'
Write-Host "Installed $Edition edition to $InstallPath" -ForegroundColor Green

# 2. Scheduled task.
if ($CreateTask) {
    $arguments = @("/task:create", "/schedule:$Schedule", "/time:$Time", "/runas:`"$RunAs`"",
                   "/format:$Format", "/changesonly", "/history", "/changelog")
    if ($ReportPath) { $arguments += "/path:`"$ReportPath`"" }
    # VailITNetInfo.exe is a windowed program; -Wait -NoNewWindow lets us see its output and exit code.
    $process = Start-Process -FilePath $exe -ArgumentList ($arguments -join ' ') -Wait -NoNewWindow -PassThru
    if ($process.ExitCode -ne 0) { throw "Creating the scheduled task failed (exit code $($process.ExitCode))." }

    # A first report straight away.
    & schtasks.exe /Run /TN VailITNetInfo | Out-Null
    Write-Host "Scheduled task 'VailITNetInfo' created and started once." -ForegroundColor Green
}

# 3. Start menu shortcut.
if ($Shortcut) {
    $lnk = Join-Path $env:ProgramData 'Microsoft\Windows\Start Menu\Programs\VailITNetInfo.lnk'
    $shell = New-Object -ComObject WScript.Shell
    $link = $shell.CreateShortcut($lnk)
    $link.TargetPath = $exe
    $link.WorkingDirectory = $InstallPath
    $link.Description = 'Show and save this computer''s network settings'
    $link.Save()
    Write-Host "Start menu shortcut created." -ForegroundColor Green
}
