# The review fixes: destinations out of the list, selection kept on rescan, top-level-only folders, history after renaming a
# destination, Ctrl+1 shortcuts, category counts, EXIF orientation, online-only files, protected PDF, Excel dates, Open with,
# single instance, critical names refused, window size and sort remembered, per-monitor DPI.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Win {
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
  [DllImport("user32.dll")] public static extern IntPtr GetWindowDpiAwarenessContext(IntPtr h);
  [DllImport("user32.dll")] public static extern bool AreDpiAwarenessContextsEqual(IntPtr a, IntPtr b);
}
"@
$r = 'C:\rev'
$in = "$r\Inbox"
Remove-Item $r -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$in\Sorted", "$in\Sub" | Out-Null
'a', 'b', 'c', 'd', 'e' | ForEach-Object { Set-Content "$in\$_.txt" "file $_" }
Set-Content "$in\Sorted\already-sorted.txt" 'old'
Set-Content "$in\Sub\deep.txt" 'deep'
Set-Content "$in\mystery.zzq" 'no app for this'
Set-Content "$in\offline.txt" 'cloud text'
(Get-Item "$in\offline.txt").Attributes = 'Archive, Offline'
Copy-Item C:\data\Good\protected.pdf, C:\data\Good\dates.xlsx $in

# A 200x100 JPEG (left red, right blue) tagged "rotate 90° clockwise" (EXIF orientation 6), as phones save portrait photos.
$bmp = New-Object System.Drawing.Bitmap 200, 100
$g = [System.Drawing.Graphics]::FromImage($bmp)
$g.FillRectangle([System.Drawing.Brushes]::Red, 0, 0, 100, 100); $g.FillRectangle([System.Drawing.Brushes]::Blue, 100, 0, 100, 100); $g.Dispose()
$ms = New-Object IO.MemoryStream; $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Jpeg); $jpg = $ms.ToArray(); $bmp.Dispose()
$tiff = [byte[]](0x49, 0x49, 0x2A, 0, 8, 0, 0, 0, 1, 0, 0x12, 0x01, 3, 0, 1, 0, 0, 0, 6, 0, 0, 0, 0, 0, 0, 0)
$payload = [byte[]](0x45, 0x78, 0x69, 0x66, 0, 0) + $tiff
$len = $payload.Length + 2
[IO.File]::WriteAllBytes("$in\rotated.jpg", [byte[]]($jpg[0..1] + [byte[]](0xFF, 0xE1, ($len -shr 8), ($len -band 255)) + $payload + $jpg[2..($jpg.Length - 1)]))

Set-Settings -Folders $in -Destinations "$in\Sorted"
Start-App
function Names { @(Get-Rows | ForEach-Object { Split-Path $_ -Leaf }) }
function Is-Selected($name) {
    $row = Get-RowElements | Where-Object { $_.Current.Name -match ('\\' + [regex]::Escape($name) + '$') } | Select-Object -First 1
    $row -and $row.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected
}
function Invoke-MenuItem([string]$Name) {
    $item = Wait-Until { foreach ($w in Get-Dialogs) { $e = Find-El $Name $CT::MenuItem $w; if ($e) { return $e } } } 5
    if (-not $item) { return "NO MENU ITEM: $Name" }
    $item.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1.5
}
function Preview-Texts { $p = Find-El 'Preview'; (@($p.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) | ForEach-Object { $_.Current.Name } | Where-Object { $_ }) -join ' | ' }

# --- 1. a destination inside the scanned folder is not listed; moving there takes the file off the list; undo brings it back ---
$names = Names
Check 'destination contents are not listed' ($names -contains 'a.txt' -and $names -notcontains 'already-sorted.txt') ($names -join ',')
Select-Rows 'a.txt'; Invoke-Button 'Move selected files here' | Out-Null; Start-Sleep 1.5
Check 'moved file leaves the list' ((Test-Path "$in\Sorted\a.txt") -and (Names) -notcontains 'a.txt') ((Names) -join ',')
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
Check 'undo puts it back on the list' ((Test-Path "$in\a.txt") -and (Names) -contains 'a.txt') ((Names) -join ',')

# --- 2. selection survives a rescan (a new folder appears in the scanned folder) ---
Select-Rows 'b.txt'
New-Item -ItemType Directory "$in\New folder" | Out-Null
Start-Sleep 4
Check 'selection kept after the automatic rescan' (Is-Selected 'b.txt') ((Names) -join ',')

# --- 3. top level only ---
Check 'subfolders included by default' ((Names) -contains 'deep.txt')
Scroll-ToTop (Find-El 'Inbox' $CT::Text)   # the sidebar may be scrolled down (it is taller than the window)
$folderText = Find-El 'Inbox' $CT::Text
Click-El $folderText -Right
Invoke-MenuItem 'Include subfolders' | Out-Null
Start-Sleep 1
Check 'top level only: subfolder files leave the list' ((Names) -notcontains 'deep.txt' -and (Names) -contains 'b.txt') ((Names) -join ',')
Check 'top level only: saved' ((Get-Content "$DataDir\settings.json" -Raw) -match '"TopLevelOnly":\s*\[\s*"C:\\\\rev\\\\Inbox"')
Check 'top level only: marked on the folder' ([bool](Find-El 'Top level only' $CT::Text))
Scroll-ToTop (Find-El 'Inbox' $CT::Text)
Click-El (Find-El 'Inbox' $CT::Text) -Right
Invoke-MenuItem 'Include subfolders' | Out-Null
Start-Sleep 1
Check 'subfolders back' ((Names) -contains 'deep.txt')

# --- 4. renaming a destination keeps its undo working ---
Select-Rows 'c.txt'; Invoke-Button 'Move selected files here' | Out-Null; Start-Sleep 1.5
Invoke-Button 'More options' | Out-Null
Invoke-MenuItem 'Rename folder…' | Out-Null
$d = Wait-Until { Get-Dialog } 5
Set-Text 'ValueBox' 'Done' $d | Out-Null
Answer-Dialog 'OK' | Out-Null; Start-Sleep 1.5
Check 'destination folder renamed' ((Test-Path "$in\Done\c.txt") -and -not (Test-Path "$in\Sorted")) (Show-Dialog)
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
Check 'undo after renaming the destination finds the file' ((Test-Path "$in\c.txt") -and -not (Test-Path "$in\Done\c.txt")) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- 5. Ctrl+1 moves to the first destination, Ctrl+Shift+1 copies ---
Check 'shortcut hint on the destination card' ([bool](Find-El 'Ctrl+1' $CT::Text))
Focus-Row 'd.txt'; Send-Keys '^1'; Start-Sleep 1.5
Check 'Ctrl+1 moves to the first destination' ((Test-Path "$in\Done\d.txt") -and -not (Test-Path "$in\d.txt")) (Show-Dialog)
Focus-Row 'e.txt'; Send-Keys '^+1'; Start-Sleep 1.5
Check 'Ctrl+Shift+1 copies' ((Test-Path "$in\Done\e.txt") -and (Test-Path "$in\e.txt")) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- 6. category counts ---
$docs = @(Names | Where-Object { $_ -like '*.txt' }).Count
$item = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::ListItem))) | Where-Object { (Get-Texts $_) -match 'Documents' } | Select-Object -First 1
Check 'Documents shows how many files it has' ((Get-Texts $item) -match "\b$docs\b") "texts='$(Get-Texts $item)' expected $docs"

# --- 7. previews: EXIF orientation, online-only file, protected PDF, Excel dates ---
Select-Rows 'rotated.jpg'; Start-Sleep 2
$img = @((Find-El 'Preview').FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Image))) | Sort-Object { $_.Current.BoundingRectangle.Width * $_.Current.BoundingRectangle.Height } | Select-Object -Last 1
$box = $img.Current.BoundingRectangle
Check 'photo shown upright (EXIF orientation applied)' ($box.Height -gt $box.Width) "image $([int]$box.Width)x$([int]$box.Height)"
Save-Shot '15-exif' | Out-Null

Select-Rows 'offline.txt'; Start-Sleep 1.5
Check 'online-only file: asks before downloading' ((Preview-Texts) -match 'online only' -and -not (Find-El 'Preview' | ForEach-Object { $_.FindFirst($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Edit)) })) (Preview-Texts)
Invoke-Button 'Download and preview' (Find-El 'Preview') | Out-Null; Start-Sleep 1.5
$edit = (Find-El 'Preview').FindFirst($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Edit))
Check 'online-only file: preview after asking' ($edit -and $edit.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value -match 'cloud text') (Preview-Texts)

Select-Rows 'protected.pdf'; Start-Sleep 2
Check 'password-protected PDF explained' ((Preview-Texts) -match 'password') (Preview-Texts)
Select-Rows 'dates.xlsx'; Start-Sleep 2
$t = Preview-Texts
Check 'Excel date shown as a date, TRUE/FALSE as text, plain numbers kept' ($t -match '2023' -and $t -match 'TRUE' -and $t -match '45000') $t

# --- 8. a file type with no app: Windows asks which app to use, Ordexa shows no error ---
Focus-Row 'mystery.zzq'; Send-Keys '{ENTER}'
$picker = Wait-Until { Get-Process OpenWith, rundll32 -ErrorAction SilentlyContinue } 10
Check 'unknown type opens the "Open with" picker' ([bool]$picker -and -not (Get-Dialog)) "processes: $(@($picker).ProcessName -join ','); $(Show-Dialog)"
Get-Process OpenWith, rundll32 -ErrorAction SilentlyContinue | Stop-Process -Force
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- 9. renaming a file to a Windows file name is refused in the dialog ---
Focus-Row 'b.txt'; Send-Keys '{F2}'
$d = Wait-Until { Get-Dialog } 5
Set-Text 'ValueBox' 'b.dll' $d | Out-Null
Check 'rename to .dll refused up front' ((Find-El 'ErrorText' $null $d).Current.Name -and -not (Find-El 'OkButton' $null $d).Current.IsEnabled) "error='$((Find-El 'ErrorText' $null $d).Current.Name)'"
Answer-Dialog 'Cancel' | Out-Null

# --- 10. a second start brings the open window forward instead of a second copy ---
Start-Process $Exe
Start-Sleep 5
Check 'only one Ordexa runs' (@(Get-Process Ordexa).Count -eq 1) "processes: $(@(Get-Process Ordexa).Count)"

# --- 11. per-monitor DPI awareness ---
$hwnd = [IntPtr](Get-MainWindow).Current.NativeWindowHandle
Check 'per-monitor DPI aware (v2)' ([Win]::AreDpiAwarenessContextsEqual([Win]::GetWindowDpiAwarenessContext($hwnd), [IntPtr](-4)))

# --- 12. window size and sort order remembered ---
$size = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::HeaderItem))) | Where-Object { $_.Current.Name -eq 'Size' } | Select-Object -First 1
$size.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1
[Win]::MoveWindow($hwnd, 60, 40, 1200, 700, $true) | Out-Null; Start-Sleep 1
(Get-MainWindow).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
Wait-Until { -not (Get-App) } 10 | Out-Null
$saved = Get-Content "$DataDir\settings.json" -Raw | ConvertFrom-Json
Check 'window size and sort saved on close' ([int]$saved.Window.Width -eq 1200 -and $saved.SortBy -eq 'Size') "window=$($saved.Window | ConvertTo-Json -Compress) sort=$($saved.SortBy)"
Start-App
$rect = (Get-MainWindow).Current.BoundingRectangle
Check 'window reopens at the saved size and place' ([Math]::Abs($rect.Width - 1200) -le 2 -and [Math]::Abs($rect.Left - 60) -le 2) "rect $rect"
$sizes = @(Get-Rows | ForEach-Object { (Get-Item -LiteralPath $_).Length })
Check 'list reopens sorted by size' (($sizes -join ',') -eq (($sizes | Sort-Object) -join ',')) ($sizes -join ',')

Check 'no crash' (-not (Test-Crashed)) (Show-Dialog)
Check 'no error log written' (-not (Test-Path "$DataDir\log.txt")) $(if (Test-Path "$DataDir\log.txt") { Get-Content "$DataDir\log.txt" -Raw })
Save-Shot '15-improvements' | Out-Null
Stop-App
