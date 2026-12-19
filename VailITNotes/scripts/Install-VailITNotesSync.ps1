<#
.SYNOPSIS
    Installs (or updates) the VailITNotes Sync Service as a Windows service. Run as administrator.

.DESCRIPTION
    - Copies the "publish-sync" folder to C:\Program Files\VailITNotes Sync
      (an existing appsettings.json there is kept, so your settings survive updates)
    - Creates the data folder C:\ProgramData\VailITNotesSync, readable only by administrators,
      SYSTEM and the service
    - Installs the "VailITNotesSync" service: starts with Windows, runs as the low-privilege
      LOCAL SERVICE account, restarts itself if it stops unexpectedly
    - Opens the port (default 5443) in Windows Firewall for private and domain networks
    - Shows the setup code and the certificate fingerprint your PCs need

    The service only ever stores encrypted notes: it cannot read them.

    Build first with .\scripts\Build-VailITNotesSync.ps1 (or use a ready-built "publish-sync" folder).

.PARAMETER AllowPublicNetworks
    Also open the firewall port on networks Windows calls "Public". Only needed for some
    internet setups (see docs\05-Sync-Service.md).

.PARAMETER Source
    The folder with VailITNotes.SyncService.exe (default: publish-sync next to the scripts folder).

.EXAMPLE
    .\scripts\Install-VailITNotesSync.ps1
#>
[CmdletBinding()]
param(
    [switch]$AllowPublicNetworks,
    [string]$Source
)

$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
if (-not $Source) { $Source = Join-Path $root 'publish-sync' }
$serviceName = 'VailITNotesSync'
$displayName = 'VailITNotes Sync Service'
$target = Join-Path $env:ProgramFiles 'VailITNotes Sync'
$exe = Join-Path $target 'VailITNotes.SyncService.exe'
$data = Join-Path $env:ProgramData 'VailITNotesSync'
$ruleName = 'VailITNotes Sync Service'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Run this from PowerShell opened with 'Run as administrator'."
}
if (-not (Test-Path (Join-Path $Source 'VailITNotes.SyncService.exe'))) {
    throw "No build found in $Source. Run .\scripts\Build-VailITNotesSync.ps1 first."
}

# Stop the old version while files are replaced.
$existing = Get-Service $serviceName -ErrorAction SilentlyContinue
if ($existing -and $existing.Status -ne 'Stopped') {
    Write-Host "Stopping the running service" -ForegroundColor Cyan
    Stop-Service $serviceName -Force
    $existing.WaitForStatus('Stopped', [TimeSpan]::FromSeconds(30))
}

Write-Host "Copying files to $target" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $target | Out-Null
$keepSettings = Test-Path (Join-Path $target 'appsettings.json')
Get-ChildItem $Source | Where-Object { -not ($keepSettings -and $_.Name -eq 'appsettings.json') } |
    Copy-Item -Destination $target -Recurse -Force
if ($keepSettings) { Write-Host "  kept your existing appsettings.json" }

# Data folder: administrators and SYSTEM full control, the service can change files, nobody else.
Write-Host "Preparing the data folder $data" -ForegroundColor Cyan
New-Item -ItemType Directory -Force -Path $data | Out-Null
& icacls.exe $data /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-19:(OI)(CI)M' /T /Q | Out-Null
if ($LASTEXITCODE -ne 0) { throw "Could not set permissions on $data." }

# The Windows Event Log needs to know the name the service logs under.
try {
    if (-not [System.Diagnostics.EventLog]::SourceExists('VailITNotes.SyncService')) {
        [System.Diagnostics.EventLog]::CreateEventSource('VailITNotes.SyncService', 'Application')
    }
}
catch {
    Write-Warning "Could not register the Event Log source: $($_.Exception.Message)"
}

if (-not $existing) {
    Write-Host "Installing the Windows service" -ForegroundColor Cyan
    New-Service -Name $serviceName -BinaryPathName "`"$exe`"" -DisplayName $displayName `
        -Description 'Keeps encrypted VailITNotes notes in sync between your PCs.' -StartupType Automatic | Out-Null
}
& sc.exe config $serviceName obj= 'NT AUTHORITY\LocalService' password= '' | Out-Null
& sc.exe failure $serviceName reset= 86400 actions= restart/5000/restart/10000/restart/60000 | Out-Null

# The port, from appsettings.json (it may have comments, so read it with a pattern).
$settingsText = Get-Content (Join-Path $target 'appsettings.json') -Raw
$port = 5443
if ($settingsText -match '"Port"\s*:\s*(\d+)') { $port = [int]$Matches[1] }

Write-Host "Opening TCP port $port in Windows Firewall" -ForegroundColor Cyan
Get-NetFirewallRule -DisplayName $ruleName -ErrorAction SilentlyContinue | Remove-NetFirewallRule
$profiles = if ($AllowPublicNetworks) { 'Domain,Private,Public' } else { 'Domain,Private' }
New-NetFirewallRule -DisplayName $ruleName -Direction Inbound -Protocol TCP -LocalPort $port `
    -Action Allow -Profile $profiles -Program $exe | Out-Null

# Make the certificate (first time) and read the setup code before the service starts.
$fingerprint = (& $exe fingerprint | Select-Object -Index 1)
$setup = (& $exe setup-code | Select-Object -First 1)

Write-Host "Starting the service" -ForegroundColor Cyan
Start-Service $serviceName
Start-Sleep -Seconds 2
$svc = Get-Service $serviceName
if ($svc.Status -ne 'Running') {
    Write-Warning "The service did not start. See Event Viewer > Windows Logs > Application (source VailITNotes.SyncService)."
}

$addresses = @("https://$($env:COMPUTERNAME):$port")
try {
    Get-NetIPAddress -AddressFamily IPv4 -ErrorAction Stop |
        Where-Object { $_.IPAddress -notlike '127.*' -and $_.IPAddress -notlike '169.254.*' } |
        ForEach-Object { $addresses += "https://$($_.IPAddress):$port" }
}
catch { }

Write-Host ""
Write-Host "VailITNotes Sync Service is installed." -ForegroundColor Green
Write-Host ""
Write-Host "In VailITNotes on each PC: Tools > Sync, and use one of these addresses:"
$addresses | ForEach-Object { Write-Host "    $_" }
Write-Host ""
Write-Host "Certificate fingerprint (check it matches when a PC connects the first time):"
Write-Host "    $fingerprint" -ForegroundColor Yellow
Write-Host ""
if ($setup -like 'Setup code:*') {
    Write-Host "On the FIRST PC choose 'Create' and enter the" -NoNewline
    Write-Host " $setup" -ForegroundColor Yellow
    Write-Host "Other PCs choose 'Join' and only need the sync passphrase you pick there."
}
else {
    Write-Host $setup
}
Write-Host ""
Write-Host "Settings: $target\appsettings.json   (restart the service after changing them)"
Write-Host "Data:     $data   (back up sync.db, server.pfx and server.pfx.key)"
