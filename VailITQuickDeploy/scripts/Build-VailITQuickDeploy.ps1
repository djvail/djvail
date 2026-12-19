<#
.SYNOPSIS
    Builds VailITQuickDeploy (service + manager) for .NET 10 and/or .NET Framework 4.8.

.DESCRIPTION
    Output:
      publish\Net10\Service    VailITQuickDeploy.exe (service + command line)
      publish\Net10\Manager    VailITQuickDeploy.Manager.exe, with ServicePackage\ = a copy of the service
      publish\Net48\Service
      publish\Net48\Manager
    and, with -Zip, dist\VailITQuickDeploy-<edition>-<version>.zip

    Needs the .NET 10 SDK (winget install Microsoft.DotNet.SDK.10). The 4.8 edition builds with it too.

.PARAMETER Edition
    Net10, Net48 or Both (default).

.PARAMETER SelfContained
    .NET 10 only: include the .NET runtime, so servers need nothing installed (about 70 MB more).

.EXAMPLE
    .\scripts\Build-VailITQuickDeploy.ps1 -Zip
.EXAMPLE
    .\scripts\Build-VailITQuickDeploy.ps1 -Edition Net10 -SelfContained
#>
[CmdletBinding()]
param(
    [ValidateSet('Net10', 'Net48', 'Both')] [string] $Edition = 'Both',
    [switch] $SelfContained,
    [switch] $Zip
)
$ErrorActionPreference = 'Stop'
$root = Split-Path -Parent $PSScriptRoot
Push-Location $root
try {
    function Invoke-Dotnet([string[]] $arguments) {
        Write-Host "dotnet $($arguments -join ' ')" -ForegroundColor DarkGray
        & dotnet @arguments
        if ($LASTEXITCODE -ne 0) { throw "dotnet failed ($LASTEXITCODE)" }
    }

    $editions = if ($Edition -eq 'Both') { 'Net10', 'Net48' } else { $Edition }
    foreach ($e in $editions) {
        $out = Join-Path $root "publish\$e"
        if (Test-Path $out) { Remove-Item $out -Recurse -Force }
        $service = "src\$e\VailITQuickDeploy.Service\VailITQuickDeploy.Service.$e.csproj"
        $manager = "src\$e\VailITQuickDeploy.Manager\VailITQuickDeploy.Manager.$e.csproj"

        if ($e -eq 'Net10') {
            $sc = if ($SelfContained) { 'true' } else { 'false' }
            $extra = if ($SelfContained) { @('-p:PublishSingleFile=true', '-p:IncludeNativeLibrariesForSelfExtract=true') } else { @() }
            Invoke-Dotnet (@('publish', $service, '-c', 'Release', '-r', 'win-x64', '--self-contained', $sc, '-p:DebugType=none', '-o', "$out\Service") + $extra)
            Invoke-Dotnet (@('publish', $manager, '-c', 'Release', '-r', 'win-x64', '--self-contained', $sc, '-p:DebugType=none', '-o', "$out\Manager") + $extra)
        }
        else {
            # .NET Framework apps are not "published": the build output is the app.
            Invoke-Dotnet @('build', $service, '-c', 'Release', '-p:DebugType=none', '-o', "$out\Service")
            Invoke-Dotnet @('build', $manager, '-c', 'Release', '-p:DebugType=none', '-o', "$out\Manager")
        }

        # The manager deploys the service from its ServicePackage folder.
        Copy-Item "$out\Service" "$out\Manager\ServicePackage" -Recurse
        Copy-Item "$root\scripts" "$out\scripts" -Recurse
        Copy-Item "$root\samples" "$out\samples" -Recurse
        Copy-Item "$root\README.md" "$out\README.md"

        $size = (Get-ChildItem "$out\Service" -Recurse -File | Measure-Object Length -Sum).Sum / 1KB
        Write-Host ("{0}: service {1:N0} KB in {2}" -f $e, $size, "$out\Service") -ForegroundColor Green

        if ($Zip) {
            $version = (Get-Item "$out\Service\VailITQuickDeploy.exe").VersionInfo.ProductVersion -replace '\+.*$', ''
            New-Item -ItemType Directory -Force "$root\dist" | Out-Null
            $zipFile = "$root\dist\VailITQuickDeploy-$e-$version.zip"
            if (Test-Path $zipFile) { Remove-Item $zipFile }
            Compress-Archive -Path "$out\*" -DestinationPath $zipFile
            Write-Host "Packed $zipFile" -ForegroundColor Green
        }
    }
}
finally { Pop-Location }
