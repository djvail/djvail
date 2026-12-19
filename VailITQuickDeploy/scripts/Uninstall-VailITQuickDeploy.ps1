<#
.SYNOPSIS
    Removes the VailITQuickDeploy service from this computer (or from -ComputerName servers).
.PARAMETER RemoveFiles
    Also delete C:\Program Files\VailITQuickDeploy.
.PARAMETER RemoveData
    Also delete C:\ProgramData\VailITQuickDeploy (configuration, keys, stored password, logs, network info).
#>
[CmdletBinding()]
param(
    [string[]] $ComputerName = @($env:COMPUTERNAME),
    [switch] $RemoveFiles,
    [switch] $RemoveData
)
Add-Type -AssemblyName System.ServiceProcess
foreach ($server in $ComputerName) {
    $svc = [System.ServiceProcess.ServiceController]::new('VailITQuickDeploy', $server)
    try { $null = $svc.Status } catch { $svc = $null }   # not installed
    if ($svc) {
        if ($svc.Status -ne 'Stopped') { $svc.Stop(); $svc.WaitForStatus('Stopped', '00:01:30') }
        sc.exe "\\$server" delete VailITQuickDeploy | Out-Null
        Write-Host "$server : service removed"
    }
    else { Write-Host "$server : service not installed" }
    if ($RemoveFiles) { Remove-Item "\\$server\C`$\Program Files\VailITQuickDeploy" -Recurse -Force -ErrorAction SilentlyContinue }
    if ($RemoveData) { Remove-Item "\\$server\C`$\ProgramData\VailITQuickDeploy" -Recurse -Force -ErrorAction SilentlyContinue }
}
