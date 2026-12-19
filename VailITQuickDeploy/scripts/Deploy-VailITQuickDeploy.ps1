<#
.SYNOPSIS
    Installs or upgrades the VailITQuickDeploy service on many servers at once - the script version
    of the Manager's "Install / upgrade" and "Push configuration".

.DESCRIPTION
    Uses only what Windows administrators already have: the admin share (\\server\C$) and the
    Service Control Manager (sc.exe \\server). Several servers are done in parallel.

    The password cannot be pushed from here without WinRM (the Manager encrypts it with each
    server's public key instead). With -Password and -UseWinRM the script runs
    'VailITQuickDeploy.exe set-password' on each server through Invoke-Command.

.EXAMPLE
    .\Deploy-VailITQuickDeploy.ps1 -ComputerName SRV01,SRV02 -Source ..\publish\Net10\Service -ConfigFile .\prod.vqd
.EXAMPLE
    Get-Content servers.txt | .\Deploy-VailITQuickDeploy.ps1 -Source .\Service -ConfigFile .\prod.vqd -Password (Read-Host -AsSecureString) -UseWinRM
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory, ValueFromPipeline)] [string[]] $ComputerName,
    [Parameter(Mandatory)] [string] $Source,
    [string] $ConfigFile,
    [securestring] $Password,
    [switch] $UseWinRM,
    [string] $InstallFolder = 'C:\Program Files\VailITQuickDeploy',
    [int] $ThrottleLimit = 8
)
begin {
    Add-Type -AssemblyName System.ServiceProcess
    $all = [System.Collections.Generic.List[string]]::new()
}
process { $all.AddRange([string[]]$ComputerName) }
end {
    $ErrorActionPreference = 'Stop'
    $Source = (Resolve-Path $Source).Path
    if (-not (Test-Path (Join-Path $Source 'VailITQuickDeploy.exe'))) { throw "VailITQuickDeploy.exe not found in $Source" }
    $plain = if ($Password) { [Runtime.InteropServices.Marshal]::PtrToStringUni([Runtime.InteropServices.Marshal]::SecureStringToGlobalAllocUnicode($Password)) }

    $work = {
        param($server, $Source, $ConfigFile, $InstallFolder)
        $ErrorActionPreference = 'Stop'
        $share = '\\' + $server + '\' + $InstallFolder.Substring(0, 1) + '$' + $InstallFolder.Substring(2)
        $data = "\\$server\C`$\ProgramData\VailITQuickDeploy"
        # ServiceController works in Windows PowerShell 5.1 and PowerShell 7 (Get-Service -ComputerName is 5.1 only).
        $svc = [System.ServiceProcess.ServiceController]::new('VailITQuickDeploy', $server)
        try { $null = $svc.Status } catch { $svc = $null }   # not installed
        if ($svc -and $svc.Status -ne 'Stopped') { $svc.Stop(); $svc.WaitForStatus('Stopped', '00:01:30') }
        New-Item -ItemType Directory -Force $share | Out-Null
        Copy-Item (Join-Path $Source '*') $share -Recurse -Force
        if (-not $svc) {
            # One verbatim command line, so the quotes inside binPath survive in every PowerShell version
            # (they must be stored in the path, or Windows has an "unquoted service path" with spaces).
            $line = "\\$server create VailITQuickDeploy binPath= `"\`"$InstallFolder\VailITQuickDeploy.exe\`"`" start= delayed-auto DisplayName= `"VailIT QuickDeploy Agent`""
            $sc = Start-Process sc.exe -ArgumentList $line -Wait -NoNewWindow -PassThru
            if ($sc.ExitCode -ne 0) { throw "sc create failed ($($sc.ExitCode))" }
            sc.exe "\\$server" failure VailITQuickDeploy reset= 86400 actions= restart/60000/restart/60000/restart/60000 | Out-Null
        }
        if ($ConfigFile) {
            New-Item -ItemType Directory -Force $data | Out-Null
            Copy-Item $ConfigFile "$data\config.vqd" -Force
        }
        $svc = [System.ServiceProcess.ServiceController]::new('VailITQuickDeploy', $server)
        $svc.Start(); $svc.WaitForStatus('Running', '00:01:00')
        "$server : installed and started"
    }

    # Runspace jobs give simple parallelism on Windows PowerShell 5.1 and PowerShell 7.
    $pool = [runspacefactory]::CreateRunspacePool(1, $ThrottleLimit); $pool.Open()
    $jobs = foreach ($s in $all) {
        $ps = [powershell]::Create().AddScript($work).AddArgument($s).AddArgument($Source).AddArgument($ConfigFile).AddArgument($InstallFolder)
        $ps.RunspacePool = $pool
        [pscustomobject]@{ Server = $s; PS = $ps; Handle = $ps.BeginInvoke() }
    }
    foreach ($j in $jobs) {
        try { $j.PS.EndInvoke($j.Handle) | Write-Host -ForegroundColor Green }
        catch { Write-Host "$($j.Server) : FAILED - $($_.Exception.InnerException.Message)" -ForegroundColor Red }
        $j.PS.Dispose()
    }
    $pool.Close()

    if ($plain -and $UseWinRM) {
        Invoke-Command -ComputerName $all -ThrottleLimit $ThrottleLimit -ScriptBlock {
            param($folder, $pw)
            # Passed in an environment variable, so it never appears on a process command line.
            $env:VQD_PASSWORD = $pw
            & (Join-Path $folder 'VailITQuickDeploy.exe') set-password --password-env VQD_PASSWORD --quiet
            Remove-Item Env:\VQD_PASSWORD
            "$env:COMPUTERNAME : password stored"
        } -ArgumentList $InstallFolder, $plain
    }
    elseif ($plain) {
        Write-Warning 'Password not delivered: add -UseWinRM, or use the Manager (Deploy > Push password).'
    }
}
