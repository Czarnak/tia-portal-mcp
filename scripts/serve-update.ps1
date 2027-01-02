<#
.SYNOPSIS
Offers a new version of the installed program from this computer, to try an update without a release.

.DESCRIPTION
Answers like GitHub at http://localhost/owner/repo until you stop it with Ctrl+C. The installed window
must be built with /p:UpdateSource=http://localhost/owner/repo. Velopack leaves out the port of the
address, so this has to be port 80. HttpListener can share it with IIS, and needs no administrator rights
for localhost.
#>
[CmdletBinding()]
param(
    # The output of build-installer.ps1 for the new version.
    [Parameter(Mandatory = $true)] [string] $UpdateFolder,
    [Parameter(Mandatory = $true)] [string] $UpdateVersion
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$files = @{}
Get-ChildItem -File $UpdateFolder | ForEach-Object { $files["/files/$($_.Name)"] = $_ }
$assets = $files.GetEnumerator() | ForEach-Object {
    @{ name = $_.Value.Name; browser_download_url = "http://localhost$($_.Key)" }
}
# The second release is like the ones before the installer existed.
$releases = ConvertTo-Json -Depth 5 @(
    @{ name = "v$UpdateVersion"; prerelease = $false; published_at = '2027-01-02T12:00:00Z'; assets = @($assets) }
    @{ name = 'v4.8.0'; prerelease = $false; published_at = '2026-12-23T12:00:00Z'; assets = @() }
)

$listener = [System.Net.HttpListener]::new()
$listener.Prefixes.Add('http://localhost/')
$listener.Start()
Write-Host "Offering version $UpdateVersion. Press Ctrl+C to stop."
try {
    while ($true) {
        $next = $listener.GetContextAsync()
        while (-not $next.Wait(200)) { } # Ctrl+C has no effect during a longer wait.
        $path = $next.Result.Request.Url.AbsolutePath
        $response = $next.Result.Response
        if ($path -eq '/api/v3/repos/owner/repo/releases') {
            $content = [System.Text.Encoding]::UTF8.GetBytes($releases)
        }
        elseif ($files.ContainsKey($path)) {
            $content = [System.IO.File]::ReadAllBytes($files[$path])
        }
        else {
            $content = [byte[]]@()
            $response.StatusCode = 404
        }
        Write-Host "$($response.StatusCode) $path"
        $response.Close($content, $true)
    }
}
finally {
    $listener.Close()
}
