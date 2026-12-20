<#
.SYNOPSIS
    Installs (or upgrades) VailITSystemAudit as a Windows service.

.DESCRIPTION
    1. Stops the service if it is already installed (upgrade).
    2. Copies the program to the install folder. An existing appsettings.json is KEPT unless
       -OverwriteConfig is given (the new one is saved as appsettings.json.new).
    3. Registers the "VailITSystemAudit" Event Log source (for the service's own messages).
    4. Optionally turns on the Windows audit policy needed for logon tracking (-ConfigureAuditPolicy).
    5. Optionally sets the network audit folder (-NetworkFolder).
    6. Creates the service (LocalSystem, Automatic delayed start, restart on failure) and starts it.

    Run from an elevated PowerShell ("Run as Administrator").
    If scripts are blocked:  Set-ExecutionPolicy -Scope Process Bypass

.PARAMETER SourcePath
    Folder containing the built program. Default: ..\publish next to this script.

.PARAMETER InstallPath
    Default: C:\Program Files\VailITSystemAudit

.PARAMETER ConfigureAuditPolicy
    Enables auditing of Logon (success + failure), Logoff (success) and Other Logon/Logoff Events
    (lock / unlock, success + failure). Without these Windows doesn't write the events at all.
    In a domain, a Group Policy may override this - set it there instead.

.PARAMETER ConfigureShareAuditPolicy
    Enables "Detailed File Share" auditing (success + failure), so changes made through network shares
    are recorded with the remote user (event 5145). This logs every file opened through a share, so the
    Security log fills much faster: use -SecurityLogSizeMB to make it bigger.

.PARAMETER SecurityLogSizeMB
    Sets the maximum size of the Security event log, e.g. 1024. The log overwrites its oldest events when full.

.PARAMETER NetworkFolder
    UNC folder on the audit server for the quarterly archive, e.g. \\auditserver\Audit$.
    The service runs as LocalSystem, so on the network it is the COMPUTER account (DOMAIN\SERVER01$):
    give that account Modify permission on the share and folder.

.EXAMPLE
    .\Install-VailITSystemAudit.ps1 -ConfigureAuditPolicy -NetworkFolder '\\auditserver\Audit$'
.EXAMPLE
    # File server: also record share changes by remote user, with a larger Security log
    .\Install-VailITSystemAudit.ps1 -ConfigureAuditPolicy -ConfigureShareAuditPolicy -SecurityLogSizeMB 2048
#>
[CmdletBinding()]
param(
    [string]$SourcePath,
    [string]$InstallPath = "$env:ProgramFiles\VailITSystemAudit",
    [string]$NetworkFolder,
    [switch]$ConfigureAuditPolicy,
    [switch]$ConfigureShareAuditPolicy,
    [int]$SecurityLogSizeMB,
    [switch]$OverwriteConfig,
    [switch]$NoStart
)

$ErrorActionPreference = 'Stop'
$ServiceName = 'VailITSystemAudit'

$principal = New-Object Security.Principal.WindowsPrincipal([Security.Principal.WindowsIdentity]::GetCurrent())
if (-not $principal.IsInRole([Security.Principal.WindowsBuiltInRole]::Administrator)) {
    throw "Please run this script from an elevated PowerShell (Run as Administrator)."
}

if (-not $SourcePath) { $SourcePath = Join-Path (Split-Path -Parent $PSScriptRoot) 'publish' }
$exe = Join-Path $SourcePath 'VailITSystemAudit.exe'
if (-not (Test-Path $exe)) {
    throw "VailITSystemAudit.exe not found in '$SourcePath'. Build first (scripts\Build-VailITSystemAudit.ps1) or pass -SourcePath."
}

# --- 1. Stop an existing installation ----------------------------------------------------------
$existing = Get-Service -Name $ServiceName -ErrorAction SilentlyContinue
if ($existing) {
    Write-Host "Stopping existing service..."
    if ($existing.Status -ne 'Stopped') { Stop-Service -Name $ServiceName -Force }
    (Get-Service -Name $ServiceName).WaitForStatus('Stopped', [TimeSpan]::FromSeconds(60))
}

# --- 2. Copy files -----------------------------------------------------------------------------
Write-Host "Copying files to $InstallPath ..."
New-Item -ItemType Directory -Path $InstallPath -Force | Out-Null
$config = Join-Path $InstallPath 'appsettings.json'
$keepConfig = (Test-Path $config) -and -not $OverwriteConfig
Get-ChildItem -Path $SourcePath | ForEach-Object {
    if ($keepConfig -and $_.Name -eq 'appsettings.json') {
        Write-Host "  Keeping your existing appsettings.json (new defaults saved as appsettings.json.new)."
        Copy-Item $_.FullName "$config.new" -Force
    }
    else {
        Copy-Item $_.FullName -Destination $InstallPath -Recurse -Force
    }
}

# Only administrators and SYSTEM may change the program or its settings.
& icacls.exe $InstallPath /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' '*S-1-5-32-545:(OI)(CI)RX' | Out-Null

# Audit data, logs and reports: SYSTEM and Administrators only (ordinary users can't read or tamper with them).
$dataFolder = "$env:ProgramData\VailITSystemAudit"
New-Item -ItemType Directory -Path $dataFolder -Force | Out-Null
& icacls.exe $dataFolder /inheritance:r /grant:r '*S-1-5-18:(OI)(CI)F' '*S-1-5-32-544:(OI)(CI)F' | Out-Null

# --- 3. Event Log source -----------------------------------------------------------------------
if (-not [System.Diagnostics.EventLog]::SourceExists($ServiceName)) {
    [System.Diagnostics.EventLog]::CreateEventSource($ServiceName, 'Application')
    Write-Host "Registered Event Log source '$ServiceName' (Application log)."
}

# --- 4. Audit policy for logon events ----------------------------------------------------------
if ($ConfigureAuditPolicy) {
    # Subcategory GUIDs work on every Windows language.
    & auditpol.exe /set /subcategory:'{0CCE9215-69AE-11D9-BED3-505054503030}' /success:enable /failure:enable | Out-Null  # Logon
    & auditpol.exe /set /subcategory:'{0CCE9216-69AE-11D9-BED3-505054503030}' /success:enable | Out-Null                  # Logoff
    & auditpol.exe /set /subcategory:'{0CCE921C-69AE-11D9-BED3-505054503030}' /success:enable /failure:enable | Out-Null  # Other Logon/Logoff (lock/unlock)
    Write-Host "Audit policy set: Logon, Logoff, Other Logon/Logoff Events."
}

if ($ConfigureShareAuditPolicy) {
    & auditpol.exe /set /subcategory:'{0CCE9244-69AE-11D9-BED3-505054503030}' /success:enable /failure:enable | Out-Null  # Detailed File Share
    Write-Host "Audit policy set: Detailed File Share (network share access, event 5145)."
}
if ($SecurityLogSizeMB -gt 0) {
    & wevtutil.exe sl Security /ms:$([int64]$SecurityLogSizeMB * 1MB) | Out-Null
    Write-Host "Security log maximum size set to $SecurityLogSizeMB MB."
}

# --- 5. Network audit folder -------------------------------------------------------------------
if ($NetworkFolder) {
    $json = Get-Content $config -Raw | ConvertFrom-Json
    $json.Audit.Archive.NetworkFolder = $NetworkFolder
    $json | ConvertTo-Json -Depth 20 | Set-Content $config -Encoding UTF8
    Write-Host "Quarterly archives will be copied to $NetworkFolder"
}

# --- 6. Create / update the service ------------------------------------------------------------
$binPath = '"' + (Join-Path $InstallPath 'VailITSystemAudit.exe') + '"'
$description = 'VailIT System Audit: records file changes (with process and user), logons and system updates, and writes monthly, quarterly and yearly reports.'
if ($existing) {
    $cim = Get-CimInstance Win32_Service -Filter "Name='$ServiceName'"
    Invoke-CimMethod -InputObject $cim -MethodName Change -Arguments @{ PathName = $binPath } | Out-Null
}
else {
    New-Service -Name $ServiceName -BinaryPathName $binPath -DisplayName 'VailIT System Audit' -StartupType Automatic | Out-Null
}
& sc.exe config $ServiceName start= delayed-auto obj= LocalSystem | Out-Null
& sc.exe description $ServiceName $description | Out-Null
& sc.exe failure $ServiceName reset= 86400 actions= restart/60000/restart/60000/restart/300000 | Out-Null

if (-not $NoStart) {
    Start-Service -Name $ServiceName
    Start-Sleep -Seconds 2
}

Get-Service -Name $ServiceName | Format-Table Name, Status, StartType, DisplayName -AutoSize
Write-Host "Installed in $InstallPath" -ForegroundColor Green
Write-Host "Settings: $config   (file exclusions apply immediately; other changes after a service restart)"
Write-Host "Check:    & '$(Join-Path $InstallPath 'VailITSystemAudit.exe')' config"
