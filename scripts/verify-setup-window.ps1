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

# Codex writes UTF-8, which matters for the "Ł" in the path below.
[Console]::OutputEncoding = [System.Text.Encoding]::UTF8
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Windows.Forms, System.Drawing

function Assert-Equal($Expected, $Actual, [string] $What) {
    if ("$Expected" -cne "$Actual") { throw "${What}: expected '$Expected', got '$Actual'." }
    Write-Host "ok  $What"
}

function Assert-Like([string] $Pattern, [string] $Actual, [string] $What) {
    if ($Actual -notlike $Pattern) { throw "${What}: expected something like '$Pattern', got '$Actual'." }
    Write-Host "ok  $What"
}

$window = $null

# --- The window -----------------------------------------------------------------------------------

function Start-Window([string] $Folder) {
    $script:process = Start-Process (Join-Path $Folder 'TiaMcpSetup.exe') -PassThru
    $processId = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::ProcessIdProperty, $script:process.Id)
    $script:window = Wait-For 'the window' {
        [System.Windows.Automation.AutomationElement]::RootElement.FindFirst('Children', $processId)
    }
}

function Stop-Window {
    $script:window.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
    if (-not $script:process.WaitForExit(10000)) { throw 'The window did not close.' }
    Assert-Equal 0 $script:process.ExitCode 'exit code of the window'
}

function Wait-For([string] $What, [scriptblock] $Condition) {
    $deadline = (Get-Date).AddSeconds(90)
    while ((Get-Date) -lt $deadline) {
        $value = & $Condition
        if ($value) { return $value }
        Start-Sleep -Milliseconds 200
    }
    throw "Timed out while waiting for $What."
}

function Find-Control([string] $Id) {
    $condition = [System.Windows.Automation.PropertyCondition]::new(
        [System.Windows.Automation.AutomationElement]::AutomationIdProperty, $Id)
    $script:window.FindFirst('Descendants', $condition)
}

# A search can miss a control while the window replaces the rows of the apps.
function Get-Control([string] $Id) { Wait-For "the control '$Id'" { Find-Control $Id } }

function Get-Text([string] $Id) { (Get-Control $Id).Current.Name }

# Windows offers the value pattern only for a text box with one line.
function Get-Result {
    (Get-Control 'result').GetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern).DocumentRange.GetText(-1)
}

function Get-AllText {
    $all = $script:window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition)
    ($all | ForEach-Object { $_.Current.Name }) -join "`n"
}

function Wait-Result([string] $Pattern) {
    Wait-For "the result '$Pattern'" { (Get-Result) -like $Pattern -and (Get-Control 'copy-report').Current.IsEnabled } | Out-Null
    Write-Host "ok  result: $Pattern"
}

function Invoke-Button([string] $Id) {
    $control = Get-Control $Id
    $pattern = $null
    if (-not $control.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref] $pattern)) {
        # A link label carries its link as a child.
        $link = $control.FindFirst('Children', [System.Windows.Automation.Condition]::TrueCondition)
        $pattern = $link.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern)
    }
    $pattern.Invoke()
}

function Select-Option([string] $Id) {
    (Get-Control $Id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select()
}

function Test-Selected([string] $Id) {
    (Get-Control $Id).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
}

function Test-Ticked([string] $Id) {
    (Get-Control $Id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On'
}

function Save-Screenshot([string] $Name) {
    $area = $script:window.Current.BoundingRectangle
    $bitmap = [System.Drawing.Bitmap]::new([int] $area.Width, [int] $area.Height)
    $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
    $graphics.CopyFromScreen([int] $area.X, [int] $area.Y, 0, 0, $bitmap.Size)
    $bitmap.Save((Join-Path $ScreenshotFolder "$Name.png"))
    $graphics.Dispose()
    $bitmap.Dispose()
}

# Everything is inside the window, and nothing covers anything else.
function Assert-Layout {
    $frame = $script:window.Current.BoundingRectangle
    $controls = $script:window.FindAll('Descendants', [System.Windows.Automation.Condition]::TrueCondition) |
        Where-Object { $_.Current.ClassName -match '\.(STATIC|BUTTON|EDIT)\.' -and -not $_.Current.BoundingRectangle.IsEmpty }
    Assert-Equal $true ($controls.Count -gt 15) 'the layout has controls to check'
    for ($i = 0; $i -lt $controls.Count; $i++) {
        $one = $controls[$i].Current
        if (-not $frame.Contains($one.BoundingRectangle)) { throw "'$($one.Name)' is outside the window." }
        for ($j = $i + 1; $j -lt $controls.Count; $j++) {
            $other = $controls[$j].Current
            $overlap = [System.Windows.Rect]::Intersect($one.BoundingRectangle, $other.BoundingRectangle)
            if (-not $overlap.IsEmpty -and $overlap.Width -gt 1 -and $overlap.Height -gt 1) {
                throw "'$($one.Name)' and '$($other.Name)' overlap."
            }
        }
    }
    Write-Host 'ok  nothing is cut off or covered'
}

# --- The AI apps ----------------------------------------------------------------------------------

function Read-Json([string] $Path) { Get-Content -LiteralPath $Path -Raw -Encoding utf8 | ConvertFrom-Json }

function Get-Property($Object, [string] $Name) {
    $property = if ($Object) { $Object.PSObject.Properties[$Name] }
    if ($property) { $property.Value }
}

function Get-FileEntry([string] $Path) {
    if (Test-Path $Path) { Get-Property (Get-Property (Read-Json $Path) 'mcpServers') 'tia-portal' }
}

# OpenCode and MiMoCode keep the program and its arguments in one list.
function Get-ListEntry([string] $Path) {
    $words = if (Test-Path $Path) { (Get-Property (Get-Property (Read-Json $Path) 'mcp') 'tia-portal')?.command }
    if ($words) { [pscustomobject]@{ command = $words[0]; args = @($words | Select-Object -Skip 1) } }
}

function Get-Entries {
    $codex = codex mcp get tia-portal --json 2>$null | Out-String
    [ordered]@{
        'Claude Desktop' = Get-FileEntry "$env:APPDATA\Claude\claude_desktop_config.json"
        'Antigravity'    = Get-FileEntry "$HOME\.gemini\config\mcp_config.json"
        'Codex'          = if ($codex.Trim()) { ($codex | ConvertFrom-Json).transport }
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

# Starts the server as an AI app does and returns the number of tools it offers.
function Get-ToolCount($Entry) {
    $start = [System.Diagnostics.ProcessStartInfo]::new($Entry.command, $Entry.args -join ' ')
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $started = [System.Diagnostics.Process]::Start($start)
    try {
        $started.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"check","version":"1"}}}')
        $null = $started.StandardOutput.ReadLine()
        $started.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
        $started.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
        ($started.StandardOutput.ReadLine() | ConvertFrom-Json).result.tools.Count
    }
    finally {
        $started.Kill()
    }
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

Invoke-Button 'copy-report'
Wait-Result 'The report is copied*'
$report = Get-Clipboard -Raw
Set-Content -Encoding utf8 (Join-Path $ScreenshotFolder 'report.txt') $report
Assert-Like '*Codex: connected: read and edit, asks first*' $report 'the report lists the apps'
foreach ($name in $env:USERNAME, $env:COMPUTERNAME) {
    if ($report -match "(?<!\w)$([regex]::Escape($name))(?!\w)") { throw "The report contains '$name'." }
}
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

# --- The program was not extracted ------------------------------------------------------------------

$alone = New-Item -ItemType Directory (Join-Path $root 'alone')
Copy-Item (Join-Path $folder 'TiaMcpSetup.exe*') $alone
Start-Window $alone
Wait-Result 'No AI app can be connected*'
Assert-Like '*Extract all files of the release into one folder*' (Get-AllText) 'the window says what to do'
Assert-Equal $false (Get-Control 'connect').Current.IsEnabled 'Connect is disabled'
Save-Screenshot '4-not-extracted'
Stop-Window

Write-Host 'ok  all checks of the setup window'
exit 0 # Codex ended with an error code above, because its entry is gone as it should be.
