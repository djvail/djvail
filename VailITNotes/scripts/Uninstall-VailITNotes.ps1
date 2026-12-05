<#
.SYNOPSIS
    Removes VailITNotes for the current Windows user.

.DESCRIPTION
    Removes the program and its shortcuts. Your encrypted notes and settings in
    %APPDATA%\VailITNotes are KEPT unless you add -RemoveNotes.

.PARAMETER RemoveNotes
    Also delete the encrypted note vault and settings. This cannot be undone.

.EXAMPLE
    .\scripts\Uninstall-VailITNotes.ps1
#>
[CmdletBinding(SupportsShouldProcess)]
param(
    [switch]$RemoveNotes
)

$ErrorActionPreference = 'Stop'
$target = Join-Path $env:LOCALAPPDATA 'Programs\VailITNotes'
$data = Join-Path $env:APPDATA 'VailITNotes'

if (Get-Process VailITNotes -ErrorAction SilentlyContinue) {
    throw "VailITNotes is running. Close it (File > Exit) and run this again."
}

foreach ($folder in 'Programs', 'Desktop', 'Startup') {
    $link = Join-Path ([Environment]::GetFolderPath($folder)) 'VailITNotes.lnk'
    if (Test-Path $link) { Remove-Item $link -Force }
}
if (Test-Path $target) {
    Remove-Item $target -Recurse -Force
    Write-Host "Removed $target"
}

if ($RemoveNotes) {
    if ($PSCmdlet.ShouldProcess($data, 'Permanently delete all notes and settings')) {
        $answer = Read-Host "Type DELETE to permanently delete all notes in $data"
        if ($answer -ceq 'DELETE') {
            Remove-Item $data -Recurse -Force
            Write-Host "Notes and settings deleted."
        }
        else {
            Write-Host "Notes kept."
        }
    }
}
else {
    Write-Host "Your notes are still in $data (encrypted)."
}
