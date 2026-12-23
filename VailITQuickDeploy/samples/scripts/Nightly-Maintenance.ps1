<#
  Example job script for VailITQuickDeploy.
  It runs as the job's Run-As user. Everything it writes (Write-Output, Write-Host, errors) goes into
  the run log: C:\ProgramData\VailITQuickDeploy\logs\runs\<date>_<job>.log on each server.
  Exit with 0 for success; any other exit code marks the job as FAILED.
#>
[CmdletBinding()]
param()
$ErrorActionPreference = 'Stop'

Write-Output "Running as $([Security.Principal.WindowsIdentity]::GetCurrent().Name) on $env:COMPUTERNAME"

# Example 1: remove IIS logs older than 30 days
$logs = 'C:\inetpub\logs\LogFiles'
if (Test-Path $logs) {
    $old = Get-ChildItem $logs -Recurse -File -Filter *.log | Where-Object LastWriteTime -lt (Get-Date).AddDays(-30)
    $old | Remove-Item -Force
    Write-Output "Removed $($old.Count) old IIS log file(s)."
}

# Example 2: report free disk space
Get-CimInstance Win32_LogicalDisk -Filter 'DriveType=3' | ForEach-Object {
    '{0} {1:N1} GB free of {2:N1} GB' -f $_.DeviceID, ($_.FreeSpace / 1GB), ($_.Size / 1GB)
}

exit 0
