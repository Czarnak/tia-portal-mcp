<#
.SYNOPSIS
Offers a new version of the installed program from this computer, to try an update without a release.

.DESCRIPTION
Answers like GitHub at http://localhost/owner/repo until you stop it with Ctrl+C. The installed window
must be built with /p:UpdateSource=http://localhost/owner/repo. Needs Python, and port 80 must be free,
because Velopack leaves out the port of the address.
#>
[CmdletBinding()]
param(
    # The output of build-installer.ps1 for the new version.
    [Parameter(Mandatory = $true)] [string] $UpdateFolder,
    [Parameter(Mandatory = $true)] [string] $UpdateVersion
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$web = Join-Path ([System.IO.Path]::GetTempPath()) "tia-mcp-update-$([guid]::NewGuid().ToString('N'))"
try {
    $repository = New-Item -ItemType Directory "$web/api/v3/repos/owner/repo"
    Copy-Item -Recurse $UpdateFolder "$web/files"
    $assets = Get-ChildItem "$web/files" | ForEach-Object {
        @{ name = $_.Name; browser_download_url = "http://localhost/files/$($_.Name)" }
    }
    # The second release is like the ones before the installer existed.
    $releases = @(
        @{ name = "v$UpdateVersion"; prerelease = $false; published_at = '2027-01-02T12:00:00Z'; assets = @($assets) }
        @{ name = 'v4.8.0'; prerelease = $false; published_at = '2026-12-23T12:00:00Z'; assets = @() }
    )
    ConvertTo-Json -Depth 5 $releases | Set-Content -Encoding utf8NoBOM "$repository/releases"
    python -m http.server 80 --bind 127.0.0.1 --directory $web
}
finally {
    Remove-Item -Recurse -Force $web
}
