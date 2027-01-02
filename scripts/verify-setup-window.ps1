<#
.SYNOPSIS
Operates the real setup window like a user and checks what it does to the AI apps.

.DESCRIPTION
Runs on a throwaway Windows machine without TIA Portal. It changes the AI apps and the local groups
of the current user, so it refuses to run outside CI. The commands codex, claude, opencode and mimo
must be on PATH, and release 4.8.0 must have connected the first two.
#>
[CmdletBinding()]
param(
    # The content of the release zip.
    [Parameter(Mandatory = $true)] [string] $AppFolder,
    [Parameter(Mandatory = $true)] [string] $ScreenshotFolder
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'
if ($env:CI -ne 'true') { throw 'This script changes the AI apps of the current user. It only runs in CI.' }

. "$PSScriptRoot/setup-window-driver.ps1"

# --- The AI apps ----------------------------------------------------------------------------------

# OpenCode and MiMoCode keep the program and its arguments in one list.
function Get-ListEntry([string] $Path) {
    $words = if (Test-Path $Path) { (Get-Property (Get-Property (Read-Json $Path) 'mcp') 'tia-portal')?.command }
    if ($words) { [pscustomobject]@{ command = $words[0]; args = @($words | Select-Object -Skip 1) } }
}

function Get-Entries {
    [ordered]@{
        'Claude Desktop' = Get-FileEntry "$env:APPDATA\Claude\claude_desktop_config.json"
        'Antigravity'    = Get-FileEntry "$HOME\.gemini\config\mcp_config.json"
        'Codex'          = Get-CodexEntry
        'Claude Code'    = Get-FileEntry "$HOME\.claude.json"
        'OpenCode'       = Get-ListEntry $openCodeFile
        'MiMoCode'       = Get-ListEntry "$HOME\.config\mimocode\mimocode.json"
    }
}

function Assert-Entries([string] $Mode) {
    $entries = Get-Entries
    foreach ($app in $entries.Keys) {
        Assert-Equal $server $entries[$app].command "$app starts the program of this folder"
        Assert-Equal "--access-mode $Mode" ($entries[$app].args -join ' ') "$app uses $Mode"
    }
}

# Asks the app itself. It starts each of its servers for the answer.
function Get-ServerList([string] $Command) {
    (& $Command mcp list 2>&1 | Out-String) -replace '\x1b\[[0-9;]*m', ''
}

function Get-Report {
    Invoke-Button 'copy-report'
    Wait-Result 'The report is copied*'
    $report = Get-Clipboard -Raw
    Add-Content -Encoding utf8 (Join-Path $ScreenshotFolder 'report.txt') $report
    $report
}

trap {
    if ($script:window) {
        Save-Screenshot 'failure'
        Write-Host "The window shows:`n$(Get-AllText)`n$(Get-Result)"
    }
    break
}

# --- Preparation ----------------------------------------------------------------------------------

New-Item -ItemType Directory -Force $ScreenshotFolder | Out-Null
$root = (New-Item -ItemType Directory (Join-Path $env:RUNNER_TEMP 'Łukasz Żółć')).FullName
$folder = Join-Path $root 'tia mcp'
Copy-Item -Recurse $AppFolder $folder
$server = Join-Path $folder 'TiaMcpServer.exe'

# The compile-time stubs stand in for an installed TIA Portal. Only doctor looks at them.
$openness = New-Item -ItemType Directory (Join-Path $root 'Portal V21\PublicAPI\V21\net48')
Copy-Item (Join-Path $PSScriptRoot '..\ref\*.dll') $openness
$env:TiaPortalLocation = Join-Path $root 'Portal V21'
New-LocalGroup -Name 'Siemens TIA Openness' | Out-Null

New-Item -ItemType Directory -Force "$env:APPDATA\Claude", "$HOME\.gemini\config" | Out-Null
'{"mcpServers":{"other":{"command":"other.exe"}},"theme":"dark"}' |
    Set-Content -Encoding utf8 "$HOME\.gemini\config\mcp_config.json"

# MiMoCode makes its folder when it starts for the first time. This user of OpenCode followed the
# guide, and chose another name for the entry.
mimo --version | Out-Null
$openCodeFile = "$HOME\.config\opencode\opencode.json"
New-Item -ItemType Directory -Force (Split-Path $openCodeFile) | Out-Null
'{"mcp":{"my-tia":{"type":"local","command":["tia-mcp","--access-mode","full"]}},"theme":"dark"}' |
    Set-Content -Encoding utf8 $openCodeFile

# --- Connections that were made without the window ----------------------------------------------------

Start-Window $folder
Wait-Result '*Connect changes them to this one*'
Save-Screenshot '0-connected-before'
Assert-Layout
foreach ($id in 'codex', 'claude-code', 'opencode') {
    Assert-Equal 'connected through the .NET tool: read and edit, without asking' (Get-Text "status-$id") "status of $id"
    Assert-Equal $true (Test-Ticked "app-$id") "$id is ticked"
}
Assert-Equal $false (Test-Ticked 'app-antigravity') 'an app that is not connected is not ticked'
Assert-Equal $true (Test-Selected 'access-full') 'the access mode in use is preselected'
Invoke-Button 'connect'
Wait-Result '*OpenCode is connected*'
Assert-Equal 'connected: read and edit, without asking' (Get-Text 'status-opencode') 'OpenCode starts this copy'
$openCode = Read-Json $openCodeFile
Assert-Equal 'my-tia' ($openCode.mcp.PSObject.Properties.Name -join ',') 'OpenCode keeps one entry'
Assert-Equal $server $openCode.mcp.'my-tia'.command[0] 'the entry of OpenCode starts the program of this folder'
foreach ($name in 'Codex', 'Claude Code') {
    Assert-Equal $server (Get-Entries)[$name].command "$name starts the program of this folder"
}
foreach ($app in @{ 'codex' = 'Codex'; 'claude-code' = 'Claude Code'; 'opencode' = 'OpenCode' }.GetEnumerator()) {
    Invoke-Button "disconnect-$($app.Key)"
    Wait-Result "$($app.Value) is disconnected*"
}
Assert-Equal 0 (@((Read-Json $openCodeFile).mcp.PSObject.Properties).Count) 'OpenCode has no entry'
Assert-Equal 'dark' (Read-Json $openCodeFile).theme 'another setting of OpenCode is kept'
Stop-Window

# --- First visit: connect everything ----------------------------------------------------------------

Start-Window $folder
Wait-Result 'Tick the AI apps*'
Save-Screenshot '1-first-start'
Assert-Layout
$text = Get-AllText
Assert-Like '*TIA Portal V21 with Openness found*' $text 'TIA Portal is found'
Assert-Like '*TIA Portal MCP * is complete*' $text 'the program is complete'
Assert-Like '*Your account is not in the Siemens TIA Openness group*' $text 'the group is missing'
Assert-Equal 'not found on this computer' (Get-Text 'status-copilot') 'status of Copilot'
foreach ($id in 'claude-desktop', 'antigravity', 'codex', 'claude-code', 'opencode', 'mimocode') {
    Assert-Equal 'not connected' (Get-Text "status-$id") "status of $id"
    Assert-Equal $true (Test-Ticked "app-$id") "$id is ticked"
}
Assert-Equal $true (Test-Selected 'access-read-only') 'reading is preselected'

Select-Option 'access-read-write'
Invoke-Button 'connect'
Wait-Result '*MiMoCode is connected*'
Save-Screenshot '2-connected'
Assert-Layout
Assert-Entries 'read-write'
$antigravity = Read-Json "$HOME\.gemini\config\mcp_config.json"
Assert-Equal 'other.exe' $antigravity.mcpServers.other.command 'another server is kept'
Assert-Equal 'dark' $antigravity.theme 'another setting is kept'
foreach ($command in 'opencode', 'mimo') {
    Assert-Like '*tia-portal connected*' (Get-ServerList $command) "$command can use the server"
}
Assert-Equal 21 (Get-ToolCount (Get-Entries)['Antigravity']) 'number of tools with read-write'

# --- Add me -----------------------------------------------------------------------------------------

Invoke-Button 'add-me'
Wait-Result '*was added to the Siemens TIA Openness group*'
$members = (Get-LocalGroupMember 'Siemens TIA Openness').SID.Value
Assert-Equal ([System.Security.Principal.WindowsIdentity]::GetCurrent().User.Value) $members 'member of the group'
Invoke-Button 'add-me'
Wait-Result '*was added to the Siemens TIA Openness group*'

# --- Report -----------------------------------------------------------------------------------------

$report = Get-Report
Assert-Like '*TIA Portal: V21*' $report 'the report names the version of TIA Portal'
Assert-Like '*Codex: connected: read and edit, asks first*' $report 'the report lists the apps'
Assert-Like '*add to group: done*' $report 'the report names the last action'
Stop-Window

# --- Second visit: change the access mode, then disconnect ------------------------------------------

Start-Window $folder
Wait-Result 'Tick the AI apps*'
Assert-Equal $true (Test-Selected 'access-read-write') 'the access mode in use is preselected'
Assert-Equal 'connected: read and edit, asks first' (Get-Text 'status-codex') 'status of Codex'
Select-Option 'access-read-only'
Invoke-Button 'connect'
Wait-Result '*MiMoCode is connected*'
Assert-Entries 'read-only'
Assert-Equal 9 (Get-ToolCount (Get-Entries)['Codex']) 'number of tools with read-only'
Save-Screenshot '3-changed'

foreach ($app in @{ 'antigravity' = 'Antigravity'; 'codex' = 'Codex'; 'claude-code' = 'Claude Code'; 'opencode' = 'OpenCode'; 'mimocode' = 'MiMoCode' }.GetEnumerator()) {
    Invoke-Button "disconnect-$($app.Key)"
    Wait-Result "$($app.Value) is disconnected*"
    Assert-Equal 'not connected' (Get-Text "status-$($app.Key)") "status of $($app.Key)"
    Assert-Equal '' (Get-Entries)[$app.Value] "$($app.Value) has no entry"
}
Assert-Equal 'other.exe' (Read-Json "$HOME\.gemini\config\mcp_config.json").mcpServers.other.command 'another server is kept'
Stop-Window

# --- Messages that name a project --------------------------------------------------------------------

$env:TIA_MCP_PROJECT_PATH = 'D:\Customer GmbH\Line4.ap21'
'not JSON' | Set-Content -Encoding utf8 $openCodeFile
Start-Window $folder
Wait-Result 'Tick the AI apps*'
Assert-Like '*D:\Customer GmbH\Line4.ap21*' (Get-AllText) 'the window shows which project is missing'
Assert-Layout
Assert-Like 'its settings cannot be read. It is not valid JSON*' (Get-Text 'status-opencode') 'the window shows what is wrong with OpenCode'
Switch-Tick 'app-opencode'
Invoke-Button 'connect'
Wait-Result "*OpenCode was not connected. *$openCodeFile*"
$report = Get-Report
Assert-Like '*failed  project-binding*' $report 'the report says which check failed'
Assert-Like '*OpenCode: its settings cannot be read*' $report 'the report says which app has a problem'
Assert-Like '*connect OpenCode: exit code 9*' $report 'the report says how the action ended'
foreach ($name in ':\', 'Customer', 'Line4', 'Żółć', $env:USERNAME, $env:COMPUTERNAME) {
    if ($report -match [regex]::Escape($name)) { throw "The report contains '$name'." }
}
Assert-Like "*D:\Customer GmbH\Line4.ap21*$openCodeFile*" (Get-Result) 'the window still shows the messages'
Assert-Equal $true ((Get-Control 'result').Current.BoundingRectangle.Height -gt 60) 'the messages have room for several lines'
Save-Screenshot '4-messages'
Stop-Window
Remove-Item Env:TIA_MCP_PROJECT_PATH

# --- The program was not extracted ------------------------------------------------------------------

$alone = New-Item -ItemType Directory (Join-Path $root 'alone')
Copy-Item (Join-Path $folder 'TiaMcpSetup.exe*') $alone
Start-Window $alone
Wait-Result 'No AI app can be connected*'
Assert-Like '*Extract all files of the release into one folder*' (Get-AllText) 'the window says what to do'
Assert-Equal $false (Get-Control 'connect').Current.IsEnabled 'Connect is disabled'
Save-Screenshot '5-not-extracted'
Stop-Window

Write-Host 'ok  all checks of the setup window'
exit 0 # Codex ended with an error code above, because its entry is gone as it should be.
