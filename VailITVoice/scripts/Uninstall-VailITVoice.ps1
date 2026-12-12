<#
.SYNOPSIS
    Removes VailITVoice and its shortcuts. Your data is kept unless you add -RemoveData.

.PARAMETER RemoveData
    Also delete %LOCALAPPDATA%\VailITVoice (encrypted database and downloaded speech models)
    and %APPDATA%\VailITVoice (settings). This cannot be undone.
#>
[CmdletBinding()]
param([switch]$RemoveData)

$ErrorActionPreference = 'Stop'
Get-Process VailITVoice -ErrorAction SilentlyContinue | Stop-Process -Force

$target = Join-Path $env:LOCALAPPDATA 'Programs\VailITVoice'
if (Test-Path $target) { Remove-Item $target -Recurse -Force }
foreach ($folder in 'Programs', 'Desktop', 'Startup') {
    $lnk = Join-Path ([Environment]::GetFolderPath($folder)) 'VailITVoice.lnk'
    if (Test-Path $lnk) { Remove-Item $lnk -Force }
}

if ($RemoveData) {
    foreach ($d in (Join-Path $env:LOCALAPPDATA 'VailITVoice'), (Join-Path $env:APPDATA 'VailITVoice')) {
        if (Test-Path $d) { Remove-Item $d -Recurse -Force }
    }
    Write-Host "VailITVoice and all its data were removed." -ForegroundColor Yellow
}
else {
    Write-Host "VailITVoice was removed. Your data is still in $env:LOCALAPPDATA\VailITVoice (use -RemoveData to delete it)." -ForegroundColor Green
}
