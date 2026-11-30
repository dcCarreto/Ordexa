# Edge cases not covered elsewhere: saved window off-screen or bigger than the screen, an unknown saved sort, a second start
# while minimized, controls without an accessible name, keyboard-only navigation, high contrast switched on live, and
# cancelling a move to another drive halfway through one big file.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Edge {
  [StructLayout(LayoutKind.Sequential)] public struct HighContrast { public int Size; public int Flags; public IntPtr Scheme; }
  [DllImport("user32.dll", SetLastError = true)] public static extern bool SystemParametersInfo(uint action, uint param, ref HighContrast value, uint flags);
  [DllImport("user32.dll")] public static extern int GetSysColor(int index);
  [DllImport("user32.dll")] public static extern bool IsIconic(IntPtr h);
  public static bool SetHighContrast(bool on) {
    var hc = new HighContrast { Size = Marshal.SizeOf(typeof(HighContrast)), Flags = on ? 1 : 0 };
    if (on) hc.Scheme = Marshal.StringToHGlobalUni("High Contrast Black");
    return SystemParametersInfo(0x43, (uint)hc.Size, ref hc, 3);
  }
}
"@
function Get-Pixel([int]$X, [int]$Y) {
    $bmp = New-Object System.Drawing.Bitmap 1, 1
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($X, $Y, 0, 0, (New-Object System.Drawing.Size 1, 1))
    $c = $bmp.GetPixel(0, 0); $g.Dispose(); $bmp.Dispose()
    '#{0:X2}{1:X2}{2:X2}' -f $c.R, $c.G, $c.B
}
function Write-Settings($Extra) {
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    $s = @{ ScanFolders = @('C:\data\Good'); Destinations = @('C:\dest\Sorted'); Language = 'en' }
    foreach ($k in $Extra.Keys) { $s[$k] = $Extra[$k] }
    $s | ConvertTo-Json -Depth 4 | Set-Content "$DataDir\settings.json" -Encoding UTF8
}
function Window-Rect { (Get-MainWindow).Current.BoundingRectangle }
$screen = [System.Windows.Forms.SystemInformation]::VirtualScreen
New-Item -ItemType Directory -Force C:\dest\Sorted | Out-Null

# --- saved window on a monitor that is gone, and an unknown saved sort column ---
Write-Settings @{ Window = @{ Left = -30000; Top = -30000; Width = 900; Height = 600; Maximized = $false }; SortBy = 'NoSuchColumn'; SortDescending = $true }
Start-App
$r = Window-Rect
Check 'window saved on a missing monitor opens on screen' ($r.Left -ge $screen.Left - 20 -and $r.Top -ge $screen.Top - 20 -and $r.Right -le $screen.Right + 20) "rect $r screen $screen"
Check 'unknown saved sort column: files still listed' (@(Get-Rows).Count -gt 5 -and -not (Test-Crashed)) "rows=$(@(Get-Rows).Count) $(Show-Dialog)"
Stop-App

# --- saved window bigger than this screen (it was saved on a larger monitor) ---
Write-Settings @{ Window = @{ Left = 0; Top = 0; Width = 6000; Height = 4000; Maximized = $false } }
Start-App
$r = Window-Rect
Check 'window saved on a bigger monitor fits this screen' ($r.Width -le $screen.Width + 20 -and $r.Height -le $screen.Height + 20) "rect $r screen $screen"
Check 'big saved window: toolbar reachable' ((Find-El 'Delete' $CT::Button) -and -not (Find-El 'Delete' $CT::Button).Current.IsOffscreen)
Stop-App

# --- a second start while the first one is minimized brings it back ---
Write-Settings @{}
Start-App
$w = Get-MainWindow
$hwnd = [IntPtr]$w.Current.NativeWindowHandle
$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).SetWindowVisualState('Minimized'); Start-Sleep 1
$wasMin = [Edge]::IsIconic($hwnd)
Start-Process $Exe; Start-Sleep 4
Check 'second start while minimized: one Ordexa, window restored' ($wasMin -and @(Get-Process Ordexa).Count -eq 1 -and -not [Edge]::IsIconic($hwnd)) "was minimized=$wasMin processes=$(@(Get-Process Ordexa).Count) still minimized=$([Edge]::IsIconic($hwnd))"

# --- every control a screen reader can reach has a real name (a tooltip alone is only read as extra help) ---
$kinds = 'Button', 'CheckBox', 'Edit', 'ComboBox', 'MenuItem', 'RadioButton', 'Hyperlink', 'ListItem', 'DataItem' | ForEach-Object { $CT::$_ }
$unnamed = foreach ($e in (Get-MainWindow).FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
    $c = $e.Current
    if ($c.ControlType -in $kinds -and -not $c.IsOffscreen -and $c.ClassName -notin 'RepeatButton', 'Thumb' -and
        (-not $c.Name -or $c.Name -match '^Ordexa\.|\{ ')) {
        "$($c.ControlType.ProgrammaticName)/$($c.ClassName)/$($c.AutomationId)/'$($c.Name)'/help='$($c.HelpText)' at $($c.BoundingRectangle)"
    }
}
Check 'every visible control has an accessible name' (-not $unnamed) "unnamed: $($unnamed -join ' ; ')"
$row = @(Get-RowElements)[0]
Check 'a file row is read as its path' ($row.Current.Name -match '^C:\\data\\Good\\[^{]+$') "'$($row.Current.Name)'"

# --- keyboard only: Tab goes everywhere (not stuck in the toolbar) and arrows move through the files ---
Click-El (Find-El 'SearchBox' $CT::Edit)   # a real click: Windows only lets the foreground app take keys
$seen = [ordered]@{}
foreach ($i in 1..40) {
    [System.Windows.Forms.SendKeys]::SendWait('{TAB}'); Start-Sleep -Milliseconds 150
    $f = $AE::FocusedElement.Current
    if ($f.ProcessId -ne (Get-App).Id) { $seen["left the app: $($f.Name)"] = $true; break }
    $seen["$($f.ControlType.ProgrammaticName)|$($f.AutomationId)|$($f.Name)"] = $true
}
$keys = @($seen.Keys)
Check 'Tab reaches the file list' ([bool]($keys | Where-Object { $_ -match '^ControlType\.(DataItem|Custom)\|.*C:\\' })) ($keys -join ' ; ')
Check 'Tab reaches the sidebar' ([bool]($keys | Where-Object { $_ -match '^ControlType\.ListItem' })) ($keys -join ' ; ')
Check 'Tab reaches the toolbar' ([bool]($keys | Where-Object { $_ -match '\|Refresh' }))
$inGrid = { $AE::FocusedElement.Current.ControlType -in $CT::Custom, $CT::DataItem }
$deadline = (Get-Date).AddSeconds(10)
while (-not (& $inGrid) -and (Get-Date) -lt $deadline) { [System.Windows.Forms.SendKeys]::SendWait('{TAB}'); Start-Sleep -Milliseconds 150 }
$selected = { @(Get-RowElements | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } | ForEach-Object { $_.Current.Name }) }
[System.Windows.Forms.SendKeys]::SendWait('{DOWN}'); Start-Sleep 0.7
$first = @(& $selected)
[System.Windows.Forms.SendKeys]::SendWait('{DOWN}'); Start-Sleep 0.7
$second = @(& $selected)
Check 'Down arrow moves to the next file' ((& $inGrid) -and $first.Count -eq 1 -and $second.Count -eq 1 -and $first[0] -ne $second[0]) "first=$first second=$second"
[System.Windows.Forms.SendKeys]::SendWait('{TAB}'); Start-Sleep 0.4
Check 'one more Tab leaves the file list' (-not (& $inGrid)) "focus=$($AE::FocusedElement.Current.Name)"

# --- high contrast switched on while the app runs, then off again ---
$sidebar = { $r = Window-Rect; Get-Pixel ([int]($r.Left + 140)) ([int]($r.Bottom - 30)) }
$normal = & $sidebar
$on = [Edge]::SetHighContrast($true); Start-Sleep 8
$window = '#{0:X2}{1:X2}{2:X2}' -f ([Edge]::GetSysColor(5) -band 255), (([Edge]::GetSysColor(5) -shr 8) -band 255), (([Edge]::GetSysColor(5) -shr 16) -band 255)
$hc = & $sidebar
Save-Shot '17-high-contrast' | Out-Null
Check 'high contrast turned on in the sandbox' $on "error=$([Runtime.InteropServices.Marshal]::GetLastWin32Error())"
Check 'high contrast: still running, no error box' (-not (Test-Crashed)) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Check 'high contrast: sidebar uses the contrast colors, not the brand' ($hc -eq $window -and $hc -ne $normal) "sidebar=$hc contrast window=$window before=$normal"
[Edge]::SetHighContrast($false) | Out-Null; Start-Sleep 8
$back = & $sidebar
Check 'high contrast off: brand colors back' ($back -eq $normal) "sidebar=$back expected=$normal"
Check 'high contrast off: no error box' (-not (Test-Crashed)) (Show-Dialog)
Stop-App

# --- cancel a move to another drive in the middle of one big file ---
$vhd = 'C:\work\cancel.vhdx'
"select vdisk file=$vhd`ndetach vdisk" | Set-Content C:\work\dp.txt -Encoding ASCII; diskpart /s C:\work\dp.txt | Out-Null
Remove-Item $vhd -Force -ErrorAction SilentlyContinue
"create vdisk file=$vhd maximum=3000 type=expandable`nselect vdisk file=$vhd`nattach vdisk`ncreate partition primary`nformat fs=ntfs quick label=TX`nassign letter=X" |
    Set-Content C:\work\dp.txt -Encoding ASCII
diskpart /s C:\work\dp.txt | Out-Null
Check 'other drive X: ready' (Test-Path 'X:\')
$src = 'C:\xmove'
Remove-Item $src -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $src, 'X:\Sorted' | Out-Null
$chunk = New-Object byte[] (4MB); (New-Object Random 7).NextBytes($chunk)
$f = [IO.File]::Create("$src\movie.bin"); foreach ($i in 1..500) { $chunk[0] = [byte]($i % 256); $f.Write($chunk, 0, $chunk.Length) }; $f.Dispose()   # 2 GB
$hash = (Get-FileHash "$src\movie.bin" -Algorithm MD5).Hash
Set-Settings -Folders $src -Destinations 'X:\Sorted'
Start-App
Select-Rows 'movie.bin'
(Find-El 'Move selected files here' $CT::Button).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
$cancel = Wait-Until { $c = Find-El 'Cancel' $CT::Button; if ($c -and $c.Current.IsEnabled) { $c } } 5
if ($cancel) { $cancel.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke() }
Wait-Until { -not (Find-El 'Cancel' $CT::Button) -or -not (Find-El 'Cancel' $CT::Button).Current.IsEnabled } 60 | Out-Null
Start-Sleep 2
if (Get-Dialog) { "after cancel: $(Show-Dialog)"; Answer-Dialog 'OK' | Out-Null }
$atSource = Test-Path "$src\movie.bin"; $atDest = Test-Path 'X:\Sorted\movie.bin'
$history = Get-Content "$DataDir\history.json" -Raw -ErrorAction SilentlyContinue
"info: cancel clicked=$([bool]$cancel) source=$atSource dest=$atDest"
Check 'cancelled cross-drive move: the file is in exactly one place' ($atSource -ne $atDest) "source=$atSource dest=$atDest"
$kept = if ($atSource) { "$src\movie.bin" } else { 'X:\Sorted\movie.bin' }
Check 'cancelled cross-drive move: that copy is whole' ((Get-FileHash $kept -Algorithm MD5).Hash -eq $hash) $kept
Check 'cancelled cross-drive move: history matches the disk' ($atDest -eq [bool]($history -match 'movie\.bin')) "dest=$atDest in history=$([bool]($history -match 'movie\.bin'))"
Check 'cancelled cross-drive move: no leftovers on X:' (@(Get-ChildItem 'X:\Sorted' -Force).Count -eq [int]$atDest) "$(Get-ChildItem 'X:\Sorted' -Force | ForEach-Object Name)"
Check 'no crash' (-not (Test-Crashed)) (Show-Dialog)
Stop-App
"select vdisk file=$vhd`ndetach vdisk" | Set-Content C:\work\dp.txt -Encoding ASCII; diskpart /s C:\work\dp.txt | Out-Null
Remove-Item $vhd, $src -Recurse -Force -ErrorAction SilentlyContinue
