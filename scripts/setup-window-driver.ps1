# What both tests of the setup window need: they dot-source this file. It finds the controls of the real
# window by their names, and reads the files of the AI apps.

# Codex writes UTF-8, which matters for the "Ł" in the path of one test.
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
    Find-Window
}

function Find-Window {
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

function Switch-Tick([string] $Id) {
    (Get-Control $Id).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Toggle()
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

function Get-CodexEntry {
    $answer = codex mcp get tia-portal --json 2>$null | Out-String
    if ($answer.Trim()) { ($answer | ConvertFrom-Json).transport }
}

# Starts the server as an AI app does.
function Start-Server($Entry) {
    $start = [System.Diagnostics.ProcessStartInfo]::new($Entry.command, $Entry.args -join ' ')
    $start.UseShellExecute = $false
    $start.RedirectStandardInput = $true
    $start.RedirectStandardOutput = $true
    $started = [System.Diagnostics.Process]::Start($start)
    $started.StandardInput.WriteLine('{"jsonrpc":"2.0","id":1,"method":"initialize","params":{"protocolVersion":"2025-06-18","capabilities":{},"clientInfo":{"name":"check","version":"1"}}}')
    $null = $started.StandardOutput.ReadLine()
    $started.StandardInput.WriteLine('{"jsonrpc":"2.0","method":"notifications/initialized"}')
    $started
}

function Get-ToolCount($Entry) {
    $started = Start-Server $Entry
    try {
        $started.StandardInput.WriteLine('{"jsonrpc":"2.0","id":2,"method":"tools/list"}')
        ($started.StandardOutput.ReadLine() | ConvertFrom-Json).result.tools.Count
    }
    finally {
        $started.Kill()
    }
}
