<#
.SYNOPSIS
Builds the installer and the files for updates from the content of the release zip.

.DESCRIPTION
Uses vpk, the packing tool of Velopack, in the version of the library in the setup window. The output
folder must not be the one of the NuGet package, because Velopack's packages end in .nupkg too.
#>
[CmdletBinding()]
param(
    # The content of the release zip.
    [Parameter(Mandatory = $true)] [string] $AppFolder,
    [Parameter(Mandatory = $true)] [string] $Version,
    # A package of an earlier version in this folder leads to a small update from that version.
    [Parameter(Mandatory = $true)] [string] $OutputFolder,
    # The GitHub repository to get the package of the previous release from.
    [string] $RepositoryUrl
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
$PSNativeCommandUseErrorActionPreference = $true

# Velopack deletes the folder of this name below %LOCALAPPDATA% when it uninstalls. It can never be
# TiaMcpServer, because the server keeps its audit log there. After a release it cannot change.
$packageId = 'TiaPortalMcp'

$project = [xml](Get-Content -Raw "$PSScriptRoot/../TiaMcpServer.Setup/TiaMcpServer.Setup.csproj")
$velopackVersion = $project.SelectSingleNode("//PackageReference[@Include='Velopack']").Version
$toolFolder = Join-Path ([System.IO.Path]::GetTempPath()) "vpk-$velopackVersion"
if (-not (Test-Path $toolFolder)) {
    dotnet tool install vpk --version $velopackVersion --tool-path $toolFolder
}
$vpk = Join-Path $toolFolder 'vpk'

if ($RepositoryUrl) {
    # A beta gets its small update from the previous beta. Nothing happens before the first release.
    $preReleases = if ($Version.Contains('-')) { '--pre' }
    & $vpk '[win]' download github --repoUrl $RepositoryUrl --channel win --outputDir $OutputFolder $preReleases
}

& $vpk '[win]' pack --packId $packageId --packVersion $Version --packDir $AppFolder `
    --packTitle 'TIA Portal MCP' --packAuthors 'Czarnak' --mainExe 'TiaMcpSetup.exe' `
    --runtime win-x64 --channel win --shortcuts StartMenuRoot --noPortable --outputDir $OutputFolder

foreach ($file in "$packageId-win-Setup.exe", "$packageId-$Version-full.nupkg", 'releases.win.json') {
    if (-not (Test-Path (Join-Path $OutputFolder $file))) { throw "The installer build did not create $file." }
}
