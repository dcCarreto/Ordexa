# UI automation helpers used inside Windows Sandbox to drive Ordexa (loaded by send.ps1 for every script).
Add-Type -AssemblyName UIAutomationClient, UIAutomationTypes, System.Drawing, System.Windows.Forms
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Native {
  [DllImport("user32.dll")] public static extern bool SetCursorPos(int x, int y);
  [DllImport("user32.dll")] public static extern void mouse_event(uint f, uint x, uint y, uint d, IntPtr e);
  [DllImport("user32.dll")] public static extern bool SetForegroundWindow(IntPtr h);
  [DllImport("user32.dll")] public static extern IntPtr GetDlgItem(IntPtr dlg, int id);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr FindWindowEx(IntPtr parent, IntPtr after, string cls, string title);
  [DllImport("user32.dll", CharSet = CharSet.Unicode)] public static extern IntPtr SendMessage(IntPtr h, int msg, IntPtr w, string l);
  [DllImport("user32.dll")] public static extern bool PostMessage(IntPtr h, int msg, IntPtr w, IntPtr l);
}
"@

$AE = [System.Windows.Automation.AutomationElement]
$Scope = [System.Windows.Automation.TreeScope]
$CT = [System.Windows.Automation.ControlType]
$Exe = 'C:\Ordexa\publish\Ordexa.exe'
$DataDir = Join-Path $env:LOCALAPPDATA 'Ordexa'

function Prop($p, $v) { New-Object System.Windows.Automation.PropertyCondition($p, $v) }

# ---------- app lifecycle ----------

function Get-App { Get-Process Ordexa -ErrorAction SilentlyContinue | Select-Object -First 1 }

function Stop-App {
    Get-Process Ordexa -ErrorAction SilentlyContinue | Stop-Process -Force
    Start-Sleep -Milliseconds 500
}

function Start-App([string]$Path = $Exe) {
    Stop-App
    Start-Process $Path | Out-Null
    if (-not (Wait-Until { Skip-LanguageQuestion; Get-MainWindow } 20)) { throw 'Ordexa main window did not appear.' }
    Start-Sleep -Milliseconds 1200
}

# The first-start language question (no language in settings.json yet), or $null.
function Get-LanguageQuestion {
    $p = Get-App
    if (-not $p) { return $null }
    $AE::RootElement.FindFirst($Scope::Children, (New-Object System.Windows.Automation.AndCondition (Prop $AE::ProcessIdProperty $p.Id), (Prop $AE::AutomationIdProperty 'LanguageDialog')))
}

# Answers the first-start language question when it is up (English), for steps about something else.
function Skip-LanguageQuestion([string]$Button = 'English') {
    $q = Get-LanguageQuestion
    if ($q) { (Find-El $Button $CT::Button $q).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
}

# Writes settings.json before starting the app (folders and destinations as given). Closing the window quits the app
# unless -Tray (the app's default is to stay in the notification area). English unless -Language "pt-BR" (or "" for none:
# the first start then asks).
function Set-Settings([string[]]$Folders = @(), [string[]]$Destinations = @(), [switch]$Tray, [string]$Language = 'en') {
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    $s = @{ ScanFolders = @($Folders); Destinations = @($Destinations); CloseToTray = [bool]$Tray }
    if ($Language) { $s.Language = $Language }
    $s | ConvertTo-Json | Set-Content "$DataDir\settings.json" -Encoding UTF8
}

function Reset-Data { Stop-App; Remove-Item $DataDir -Recurse -Force -ErrorAction SilentlyContinue }

# True when the app crashed or showed the unhandled-error box.
function Test-Crashed {
    if (-not (Get-App)) { return $true }
    [bool](Get-Dialogs | Where-Object { (Get-Texts $_) -match 'Something went wrong|unexpected|Unhandled|Exception' })
}

# ---------- windows ----------

# The WPF main window (an error box shown at startup is also top-level, so match the WPF window class).
function Get-MainWindow {
    $p = Get-App
    if (-not $p) { return $null }
    # WPF windows report ClassName "Window"; context menus and tooltips are separate "Popup" windows.
    @($AE::RootElement.FindAll($Scope::Children, (Prop $AE::ProcessIdProperty $p.Id))) |
        Where-Object { $_.Current.ClassName -eq 'Window' -and $_.Current.AutomationId -ne 'LanguageDialog' } | Select-Object -First 1
}

# All windows of the app other than the main one: dialogs and message boxes, innermost last.
function Get-Dialogs {
    $p = Get-App
    if (-not $p) { return @() }
    $mainWindow = Get-MainWindow
    $main = if ($mainWindow) { $mainWindow.Current.NativeWindowHandle } else { -1 }
    $result = New-Object System.Collections.ArrayList
    $queue = New-Object System.Collections.Queue
    foreach ($w in $AE::RootElement.FindAll($Scope::Children, (Prop $AE::ProcessIdProperty $p.Id))) { $queue.Enqueue($w) }
    while ($queue.Count) {
        $w = $queue.Dequeue()
        if ($w.Current.NativeWindowHandle -ne $main) { [void]$result.Add($w) }
        foreach ($child in $w.FindAll($Scope::Children, (Prop $AE::ControlTypeProperty $CT::Window))) { $queue.Enqueue($child) }
    }
    $result.ToArray()
}

function Get-Dialog { $d = @(Get-Dialogs); if ($d.Count) { $d[-1] } }

function Get-Texts($El) {
    if (-not $El) { return '' }
    # Win32 message boxes expose their text on elements that are not always ControlType.Text.
    $cond = if ($El.Current.ClassName -eq '#32770') { [System.Windows.Automation.Condition]::TrueCondition } else { Prop $AE::ControlTypeProperty $CT::Text }
    (@($El.FindAll($Scope::Descendants, $cond)) | Where-Object { $_.Current.ControlType -ne $CT::Button } |
        ForEach-Object { $_.Current.Name } | Where-Object { $_ } | Select-Object -Unique) -join ' | '
}

# Prints the innermost dialog's title and texts (or "no dialog").
function Show-Dialog {
    $d = Get-Dialog
    if ($d) { "dialog [$($d.Current.Name)]: $(Get-Texts $d)" } else { 'no dialog' }
}

# ---------- finding and acting ----------

# Finds an element by Name, tooltip (HelpText) or AutomationId (x:Name).
function Find-El([string]$Name, $Type, $In) {
    if (-not $In) { $In = Get-MainWindow }
    if (-not $In) { return $null }
    $cond = if ($Type) { Prop $AE::ControlTypeProperty $Type } else { [System.Windows.Automation.Condition]::TrueCondition }
    foreach ($e in $In.FindAll($Scope::Descendants, $cond)) {
        $c = $e.Current
        if ($c.Name -eq $Name -or $c.HelpText -eq $Name -or $c.AutomationId -eq $Name) { return $e }
    }
    $null
}

# Scrolls the nearest scrollable container of an element (the sidebar, a list) back to its top.
function Scroll-ToTop($El) {
    $walker = [System.Windows.Automation.TreeWalker]::ControlViewWalker
    for ($x = $El; $x; $x = $walker.GetParent($x)) {
        $scroll = $null
        if ($x.TryGetCurrentPattern([System.Windows.Automation.ScrollPattern]::Pattern, [ref]$scroll) -and $scroll.Current.VerticallyScrollable) {
            $scroll.SetScrollPercent([System.Windows.Automation.ScrollPattern]::NoScroll, 0); Start-Sleep -Milliseconds 500; return
        }
    }
}

function Invoke-Button([string]$Name, $In) {
    $b = Find-El $Name $CT::Button $In
    if (-not $b) { $b = Find-El $Name $null $In }
    if (-not $b) { return "NOT FOUND: $Name" }
    if (-not $b.Current.IsEnabled) { return "DISABLED: $Name" }
    $pattern = $null
    if ($b.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$pattern)) { $pattern.Invoke() }
    else { Click-El $b }
    Start-Sleep -Milliseconds 700
    "clicked: $Name"
}

# A real mouse click in the middle of an element (needed for Win32 message boxes).
function Click-El($El, [switch]$Right, [switch]$Double) {
    $r = $El.Current.BoundingRectangle
    $hwnd = $El.Current.NativeWindowHandle
    [Native]::SetCursorPos([int]($r.X + $r.Width / 2), [int]($r.Y + $r.Height / 2)) | Out-Null
    $down, $up = if ($Right) { 8, 16 } else { 2, 4 }
    1..($(if ($Double) { 2 } else { 1 })) | ForEach-Object {
        [Native]::mouse_event($down, 0, 0, 0, [IntPtr]::Zero); [Native]::mouse_event($up, 0, 0, 0, [IntPtr]::Zero)
    }
    Start-Sleep -Milliseconds 400
}

# Clicks a button in the innermost dialog; prints what the dialog said.
function Answer-Dialog([string]$Button) {
    Start-Sleep -Milliseconds 600
    $d = Get-Dialog
    if (-not $d) { return 'no dialog' }
    "dialog [$($d.Current.Name)]: $(Get-Texts $d)"
    # Win32 message box buttons are not always exposed as ControlType.Button: match by name only.
    $b = Find-El $Button $CT::Button $d
    if (-not $b) { $b = Find-El $Button $null $d }
    if (-not $b) { return "NOT FOUND in dialog: $Button" }
    if ($d.Current.ClassName -eq '#32770') { [Native]::SetForegroundWindow([IntPtr]$d.Current.NativeWindowHandle) | Out-Null; Click-El $b }
    else { $b.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
    Start-Sleep -Milliseconds 800
    "answered: $Button"
}

function Set-Text([string]$Name, [string]$Value, $In) {
    $e = Find-El $Name $CT::Edit $In
    if (-not $e) { return "NOT FOUND: $Name" }
    $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($Value)
    Start-Sleep -Milliseconds 400
}

function Set-Check([string]$Name, [bool]$On, $In) {
    $e = Find-El $Name $CT::CheckBox $In
    $t = $e.GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern)
    if (($t.Current.ToggleState -eq 'On') -ne $On) { $t.Toggle() }
}

# ---------- file grid ----------

# Every row, including the ones the virtualized grid has not created yet (ItemContainerPattern walks them all).
function Get-RowElements {
    $grid = Find-El 'FileGrid' $CT::DataGrid
    if (-not $grid) { return @() }
    $items = $grid.GetCurrentPattern([System.Windows.Automation.ItemContainerPattern]::Pattern)
    $result = @()
    $item = $items.FindItemByProperty($null, $null, $null)
    while ($item) {
        $result += $item
        $item = $items.FindItemByProperty($item, $null, $null)
    }
    $result
}

function Realize($Row) {
    $v = $null
    if ($Row.TryGetCurrentPattern([System.Windows.Automation.VirtualizedItemPattern]::Pattern, [ref]$v)) { $v.Realize(); Start-Sleep -Milliseconds 200 }
}

# File paths shown in the grid (a row's name is its full path: FileItem.ToString()).
function Get-Rows {
    Get-RowElements | ForEach-Object { $_.Current.Name }
}

# Selects the rows whose path ends with each given name (first replaces the selection, others are added).
function Select-Rows([string[]]$Names) {
    $first = $true
    $rows = Get-RowElements
    foreach ($n in $Names) {
        $row = $rows | Where-Object { $_.Current.Name -match ('\\' + [regex]::Escape($n) + '$') } | Select-Object -First 1
        if (-not $row) { "ROW NOT FOUND: $n"; continue }
        Realize $row
        $sel = $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern)
        if ($first) { $sel.Select() } else { $sel.AddToSelection() }
        $first = $false
    }
    Start-Sleep -Milliseconds 600
}

# Sends keys to the app (SendKeys syntax: {DEL}, +{DEL}, {F2}, ^z, {ENTER}). Clicks the element first to focus it.
function Send-Keys([string]$Keys, $FocusOn) {
    if ($FocusOn) { Click-El $FocusOn }
    else { $w = Get-MainWindow; [Native]::SetForegroundWindow([IntPtr]$w.Current.NativeWindowHandle) | Out-Null }
    [System.Windows.Forms.SendKeys]::SendWait($Keys)
    Start-Sleep -Milliseconds 700
}

function Focus-Row([string]$Name) {
    $row = Get-RowElements | Where-Object { $_.Current.Name -match ('\\' + [regex]::Escape($Name) + '$') } | Select-Object -First 1
    if ($row) { Realize $row; Click-El $row } else { "ROW NOT FOUND: $Name" }
}

# ---------- Windows file/folder dialogs ----------

# Types a path into the open Windows folder/file dialog and presses its OK button (or Cancel with -Cancel).
# Its Win32 controls are not exposed through UI Automation in the sandbox, so they are driven by control id.
function Complete-FileDialog([string]$Path, [switch]$Cancel) {
    $d = Wait-Until { Get-Dialogs | Where-Object { $_.Current.ClassName -eq '#32770' -and $_.Current.Name -match 'Select|Open|Folder' } | Select-Object -First 1 } 8
    if (-not $d) { return 'no file dialog' }
    $all = @($d.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition))
    if (-not $Cancel) {
        # the file name box is a plain Win32 Edit (the other edit is the search box)
        $edit = $all | Where-Object { $_.Current.ClassName -eq 'Edit' -and $_.Current.NativeWindowHandle -ne 0 } | Select-Object -First 1
        if (-not $edit) { return 'file name box not found' }
        [Native]::SendMessage([IntPtr]$edit.Current.NativeWindowHandle, 0x000C, [IntPtr]::Zero, $Path) | Out-Null   # WM_SETTEXT
    }
    $id = if ($Cancel) { '2' } else { '1' }
    $button = $all | Where-Object { $_.Current.ClassName -eq 'Button' -and $_.Current.AutomationId -eq $id } | Select-Object -First 1
    if (-not $button) { return "dialog button $id not found" }
    # WM_COMMAND(id, BN_CLICKED) to the dialog: works even when the dialog is not the foreground window (BM_CLICK does not).
    # A typed folder path first navigates into the folder; the next OK selects it (same as a person pressing twice).
    $hwnd = $d.Current.NativeWindowHandle
    foreach ($attempt in 1..3) {
        if ($attempt -gt 1 -and $edit) {
            # now inside the folder: an empty name box means "this folder"
            $edit = @($d.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) | Where-Object { $_.Current.ClassName -eq 'Edit' -and $_.Current.NativeWindowHandle -ne 0 } | Select-Object -First 1
            if ($edit) { [Native]::SendMessage([IntPtr]$edit.Current.NativeWindowHandle, 0x000C, [IntPtr]::Zero, '') | Out-Null }
        }
        [Native]::PostMessage([IntPtr]$hwnd, 0x0111, [IntPtr][int]$id, [IntPtr]$button.Current.NativeWindowHandle) | Out-Null
        Start-Sleep 1.5
        if (-not (Get-Dialogs | Where-Object { $_.Current.NativeWindowHandle -eq $hwnd })) { break }
    }
    Start-Sleep 1
}

# ---------- misc ----------

function Wait-Until([scriptblock]$Condition, [int]$Seconds = 10) {
    $deadline = (Get-Date).AddSeconds($Seconds)
    while ((Get-Date) -lt $deadline) {
        $r = & $Condition
        if ($r) { return $r }
        Start-Sleep -Milliseconds 250
    }
    $null
}

# Full-screen screenshot saved to C:\io\outbox\shots\<name>.png (visible from the host).
function Save-Shot([string]$Name) {
    $b = [System.Windows.Forms.Screen]::PrimaryScreen.Bounds
    $bmp = New-Object System.Drawing.Bitmap $b.Width, $b.Height
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($b.Location, [System.Drawing.Point]::Empty, $b.Size)
    $bmp.Save("C:\io\outbox\shots\$Name.png")
    $g.Dispose(); $bmp.Dispose()
    "shot: $Name"
}

function Check([string]$Label, [bool]$Ok, [string]$Detail = '') {
    "$(if ($Ok) { 'PASS' } else { 'FAIL' })  $Label$(if ($Detail) { " -- $Detail" })"
}

Export-ModuleMember -Function * -Variable AE, Scope, CT, Exe, DataDir
