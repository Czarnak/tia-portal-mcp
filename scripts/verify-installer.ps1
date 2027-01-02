<#
.SYNOPSIS
Installs the program like a user, updates it from a local copy of GitHub, and uninstalls it.

.DESCRIPTION
Runs on a throwaway Windows machine without TIA Portal. It changes the AI apps of the current user, so
it refuses to run outside CI. The commands codex and claude must be on PATH, and port 80 must be free.
#>
[CmdletBinding()]
param(
    [Parameter(Mandatory = $true)] [string] $Installer,
    [Parameter(Mandatory = $true)] [string] $InstallerVersion,
    [Parameter(Mandatory = $true)] [string] $UpdateInstaller,
    # The output of build-installer.ps1 for that newer version.
    [Parameter(Mandatory = $true)] [string] $UpdateFolder,
    [Parameter(Mandatory = $true)] [string] $UpdateVersion,
    [Parameter(Mandatory = $true)] [string] $ScreenshotFolder
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true') { throw 'This script changes the AI apps of the current user. It only runs in CI.' }

. "$PSScriptRoot/setup-window-driver.ps1"

$root = "$env:LOCALAPPDATA\TiaPortalMcp"
$server = "$root\current\TiaMcpServer.exe"
$shortcut = "$env:APPDATA\Microsoft\Windows\Start Menu\Programs\TIA Portal MCP.lnk"
$registryKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Uninstall\TiaPortalMcp'
$log = "$env:LOCALAPPDATA\velopack\velopack_TiaPortalMcp.log"

# The installer and the updater start the window themselves. Before, they start the same program without
# a window, to let it know what happened.
function Connect-Window {
    $script:process = Wait-For 'the program' {
        Get-Process TiaMcpSetup -ErrorAction Ignore | Where-Object MainWindowHandle -ne 0 | Select-Object -First 1
    }
    Assert-Equal "$root\current\TiaMcpSetup.exe" $script:process.Path 'the installed window opened'
    Find-Window
}

function Close-Window {
    $script:window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $script:process.WaitForExit(10000)) { throw 'The window did not close.' }
}

function Get-Entries {
    [ordered]@{
        'Claude Desktop' = Get-FileEntry "$env:APPDATA\Claude\claude_desktop_config.json"
        'Antigravity'    = Get-FileEntry "$HOME\.gemini\config\mcp_config.json"
        'Codex'          = Get-CodexEntry
        'Claude Code'    = Get-FileEntry "$HOME\.claude.json"
    }
}

function Assert-Gone([string] $Path, [string] $What) {
    if (Test-Path $Path) { throw "There is still $What." }
    Write-Host "ok  there is not $What"
}

function Assert-Installed([string] $Version) {
    Assert-Equal $true (Test-Path $server) 'the server is installed'
    Assert-Equal $Version (& $server --version) 'version of the server'
    $entry = Get-ItemProperty $registryKey
    Assert-Equal 'TIA Portal MCP' $entry.DisplayName 'name in the installed apps of Windows'
    Assert-Equal $Version $entry.DisplayVersion 'version in the installed apps of Windows'
    Assert-Equal $true (Test-Path $shortcut) 'the start menu has an entry'
    Assert-Gone "$HOME\Desktop\TIA Portal MCP.lnk" 'an entry on the desktop'
}

function Assert-Connected {
    $entries = Get-Entries
    foreach ($app in $entries.Keys) {
        Assert-Equal $server $entries[$app].command "$app starts the installed program"
    }
    Assert-Equal 21 (Get-ToolCount $entries['Codex']) 'number of tools with read-write'
}

function Test-Enabled([string] $Id) { (Get-Control $Id).Current.IsEnabled }

function Write-Log {
    Write-Host '--- Log of the installer, the updater and the window'
    if (Test-Path $log) { Get-Content $log | Write-Host }
}

trap {
    if ($script:window) {
        Save-Screenshot 'installer-failure'
        try { Write-Host "The window shows:`n$(Get-AllText)`n$(Get-Result)" } catch { Write-Host 'The window is gone.' }
    }
    Write-Log
    break
}

# --- Preparation ----------------------------------------------------------------------------------

New-Item -ItemType Directory -Force $ScreenshotFolder | Out-Null
New-Item -ItemType Directory -Force "$env:APPDATA\Claude", "$HOME\.gemini\config" | Out-Null
'{"mcpServers":{"other":{"command":"other.exe"}},"theme":"dark"}' |
    Set-Content -Encoding utf8 "$HOME\.gemini\config\mcp_config.json"

# The server writes its audit log here.
$auditLog = "$env:LOCALAPPDATA\TiaMcpServer\audit\writes-2027-01-02.jsonl"
New-Item -ItemType Directory -Force (Split-Path $auditLog) | Out-Null
'{"kept":true}' | Set-Content $auditLog

# --- Install --------------------------------------------------------------------------------------

$setup = Start-Process $Installer -PassThru
Connect-Window
Wait-Result 'Tick the AI apps*'
if (-not $setup.WaitForExit(30000)) { throw 'The installer is still running.' }
Assert-Equal 0 $setup.ExitCode 'exit code of the installer'
Assert-Installed $InstallerVersion
Save-Screenshot 'installer-1-first-start'

# The local copy of GitHub does not run yet, like on a computer without internet access.
Wait-For 'the answer about new versions' { (Get-AllText) -like '*New versions could not be looked up*' } | Out-Null
Assert-Layout

Select-Option 'access-read-write'
Invoke-Button 'connect'
Wait-Result '*Claude Code is connected*'
Assert-Connected
Close-Window

# --- A downloaded update must not stop a running server -------------------------------------------------

$app = Start-Server (Get-Entries)['Codex']
Copy-Item "$UpdateFolder\TiaPortalMcp-$UpdateVersion-full.nupkg" "$root\packages"
Start-Process $shortcut
Connect-Window
Wait-Result 'Tick the AI apps*'
Close-Window
Assert-Equal $true (-not $app.HasExited) 'the server still runs'
Assert-Installed $InstallerVersion
$app.Kill()
Remove-Item "$root\packages\TiaPortalMcp-$UpdateVersion-full.nupkg"

# --- A new version --------------------------------------------------------------------------------

$github = Start-Process pwsh "-File `"$PSScriptRoot\serve-update.ps1`" -UpdateFolder `"$UpdateFolder`" -UpdateVersion $UpdateVersion" -PassThru -NoNewWindow
Wait-For 'the local copy of GitHub' { Test-Connection localhost -TcpPort 80 -Quiet } | Out-Null

Start-Process $shortcut
Connect-Window
Wait-For 'the offer' { Find-Control 'update' } | Out-Null
Assert-Like "*Version $UpdateVersion is available*" (Get-AllText) 'the window offers the new version'
Assert-Equal $true (Test-Enabled 'update') 'Update is enabled'
Save-Screenshot 'installer-2-update'
Assert-Layout

# An AI app starts the server and closes it again.
$app = Start-Server (Get-Entries)['Codex']
Wait-For 'the disabled button' { -not (Test-Enabled 'update') } | Out-Null
Assert-Like '*An AI app is using this program. Close your AI apps to update.*' (Get-AllText) 'the window says what to close'
Save-Screenshot 'installer-3-in-use'
$app.Kill()
Wait-For 'the enabled button' { Test-Enabled 'update' } | Out-Null

$before = $script:process
Invoke-Button 'update'
if (-not $before.WaitForExit(120000)) { throw 'The old window is still open.' }
Connect-Window
Wait-Result "TIA Portal MCP was updated to $UpdateVersion*"
Save-Screenshot 'installer-4-updated'
Assert-Installed $UpdateVersion
Assert-Connected
Assert-Equal '{"kept":true}' (Get-Content $auditLog) 'the audit log is kept'
Assert-Like '*Delta update download complete*' (Get-Content -Raw $log) 'only the changes were downloaded'
Close-Window

# --- Install over it ------------------------------------------------------------------------------

# A computer without internet access gets a new version this way. "--silent" answers the question
# whether to replace the installed copy.
$setup = Start-Process $UpdateInstaller '--silent' -PassThru
if (-not $setup.WaitForExit(120000)) { throw 'The installer is still running.' }
Assert-Equal 0 $setup.ExitCode 'exit code of the installer'
Get-Process TiaMcpSetup -ErrorAction Ignore | Stop-Process
Assert-Installed $UpdateVersion
Assert-Connected
Assert-Equal '{"kept":true}' (Get-Content $auditLog) 'the audit log is kept'

# --- Uninstall ------------------------------------------------------------------------------------

$command = (Get-ItemProperty $registryKey).QuietUninstallString
Write-Host "Windows runs: $command"
$watch = [System.Diagnostics.Stopwatch]::StartNew()
cmd /c $command
Write-Host "The uninstaller took $([int] $watch.Elapsed.TotalSeconds) seconds."
Wait-For 'the end of the program folder' { -not (Test-Path $server) } | Out-Null
foreach ($app in (Get-Entries).GetEnumerator()) { Assert-Equal '' $app.Value "$($app.Key) has no entry" }
Assert-Equal 'other.exe' (Read-Json "$HOME\.gemini\config\mcp_config.json").mcpServers.other.command 'another server is kept'
Assert-Gone $registryKey 'the entry in the installed apps of Windows'
Assert-Gone $shortcut 'the entry in the start menu'
Assert-Equal '{"kept":true}' (Get-Content $auditLog) 'the audit log is kept'
if (Test-Path $root) { Get-ChildItem -Recurse -Force $root | ForEach-Object { Write-Host "left behind: $($_.FullName)" } }

$github.Kill($true)
Write-Log
Write-Host 'ok  all checks of the installer'
exit 0 # Codex ended with an error code above, because its entry is gone as it should be.
