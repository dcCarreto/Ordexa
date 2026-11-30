# Visual identity: dark only (whatever the Windows setting), own dark message box, fixed accent, toolbar overflow, screenshots of every screen.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
Add-Type @"
using System; using System.Runtime.InteropServices;
public static class Theme {
  [DllImport("user32.dll", CharSet = CharSet.Unicode)]
  public static extern IntPtr SendMessageTimeout(IntPtr h, int msg, IntPtr w, string l, int flags, int timeout, out IntPtr result);
  [DllImport("user32.dll")] public static extern bool MoveWindow(IntPtr h, int x, int y, int w, int ht, bool repaint);
}
"@

function Set-Theme([bool]$Dark) {
    $key = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Themes\Personalize'
    New-Item $key -Force -ErrorAction SilentlyContinue | Out-Null
    Set-ItemProperty $key AppsUseLightTheme ([int](-not $Dark)) -Type DWord
    Set-ItemProperty $key SystemUsesLightTheme ([int](-not $Dark)) -Type DWord
    $r = [IntPtr]::Zero
    [Theme]::SendMessageTimeout([IntPtr]0xffff, 0x1A, [IntPtr]::Zero, 'ImmersiveColorSet', 2, 3000, [ref]$r) | Out-Null
    Start-Sleep 2
}

function Get-Pixel([int]$X, [int]$Y) {
    $bmp = New-Object System.Drawing.Bitmap 1, 1
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.CopyFromScreen($X, $Y, 0, 0, (New-Object System.Drawing.Size 1, 1))
    $c = $bmp.GetPixel(0, 0); $g.Dispose(); $bmp.Dispose()
    '#{0:X2}{1:X2}{2:X2}' -f $c.R, $c.G, $c.B
}

function Near([string]$A, [string]$B, [int]$Tolerance = 4) {
    0..2 | ForEach-Object { [Math]::Abs([Convert]::ToInt32($A.Substring(1 + 2 * $_, 2), 16) - [Convert]::ToInt32($B.Substring(1 + 2 * $_, 2), 16)) -le $Tolerance } |
        Where-Object { -not $_ } | Measure-Object | ForEach-Object { $_.Count -eq 0 }
}

# A point inside the sidebar below its content (plain sidebar background).
function Get-SidebarPoint { $r = (Get-MainWindow).Current.BoundingRectangle; @([int]($r.Left + 140), [int]($r.Bottom - 30)) }

New-Item -ItemType Directory -Force C:\dest\Sorted | Out-Null
Set-Content C:\dest\Sorted\readme.md 'already here'
Set-Settings -Folders 'C:\data\Good', 'C:\data\Broken', 'C:\data\Game' -Destinations 'C:\dest\Sorted', 'C:\dest\Missing'

# ---------- dark only: also with Windows in light mode ----------
Set-Theme $false
Start-App
Save-Shot '14-dark-main-windows-light' | Out-Null
$p = Get-SidebarPoint
$c = Get-Pixel @p
Check 'dark even with Windows in light mode: sidebar' (Near $c '#161A19') $c

Select-Rows 'readme.md'
Start-Sleep 1
$row = Get-RowElements | Where-Object { $_.Current.Name -match 'readme\.md' -or (Get-Texts $_) -match 'readme\.md' } | Select-Object -First 1
if ($row) {
    $r = $row.Current.BoundingRectangle
    $bar = Get-Pixel ([int]($r.Left + 3)) ([int]($r.Top + $r.Height / 2))
    Check 'selected row shows the brand accent bar (not the Windows accent)' (Near $bar '#5CC8BA' 12) $bar
} else { Check 'selected row found' $false }
Save-Shot '14-dark-selected' | Out-Null

# Ordexa's own message box: dark, not Windows' light one
Invoke-Button 'Delete' | Out-Null
$box = Wait-Until { Get-Dialog } 10
$br = $box.Current.BoundingRectangle
$bg = Get-Pixel ([int]($br.Left + $br.Width - 40)) ([int]($br.Top + 60))
Save-Shot '14-dark-message' | Out-Null
Check 'message box is Ordexa''s dark one' ($box.Current.ClassName -ne '#32770' -and (Near $bg '#232A29' 10)) "class=$($box.Current.ClassName) bg=$bg $(Show-Dialog)"
Answer-Dialog 'No' | Out-Null
Check 'No keeps the file' (Test-Path C:\dest\Sorted\readme.md)

# Dialogs
Invoke-Button 'Copy selected files here' | Out-Null
Wait-Until { Get-Dialog } 10 | Out-Null
Save-Shot '14-dark-conflict' | Out-Null
Check 'conflict dialog keeps its buttons' ([bool](Find-El 'Keep both' $null (Get-Dialog)) -and [bool](Find-El 'Skip' $null (Get-Dialog))) (Show-Dialog)
Answer-Dialog 'Skip' | Out-Null

Invoke-Button 'Add destination' | Out-Null
Wait-Until { Get-Dialog } 10 | Out-Null
Set-Text 'LocationBox' 'Q:\nowhere' (Get-Dialog) | Out-Null
Set-Text 'NameBox' 'Box' (Get-Dialog) | Out-Null
Start-Sleep 1
Save-Shot '14-dark-destination-error' | Out-Null
Check 'destination error still readable' ((Find-El 'ErrorText' $null (Get-Dialog)).Current.Name -match 'Q:') (Show-Dialog)
Answer-Dialog 'Cancel' | Out-Null

Select-Rows 'readme.md', 'data.csv'
Invoke-Button 'Batch rename…' | Out-Null
Wait-Until { Get-Dialog } 10 | Out-Null
Set-Text 'PatternBox' 'bad:name' (Get-Dialog) | Out-Null
Start-Sleep 1
Save-Shot '14-dark-batch-error' | Out-Null
Set-Text 'PatternBox' '{name}-x' (Get-Dialog) | Out-Null
Start-Sleep 1
Save-Shot '14-dark-batch-ok' | Out-Null
Answer-Dialog 'Cancel' | Out-Null

Select-Rows 'readme.md'
Invoke-Button 'Rename' | Out-Null
Wait-Until { Get-Dialog } 10 | Out-Null
Set-Text 'ValueBox' 'bad:name' (Get-Dialog) | Out-Null
Start-Sleep 1
Save-Shot '14-dark-rename-error' | Out-Null
Answer-Dialog 'Cancel' | Out-Null

# ---------- Windows switching between light and dark changes nothing ----------
function Set-WindowSize([int]$W, [int]$H) {
    [Theme]::MoveWindow([IntPtr](Get-MainWindow).Current.NativeWindowHandle, 10, 10, $W, $H, $true) | Out-Null
    Start-Sleep 1
}
Set-Theme $true
Set-Theme $false
$p = Get-SidebarPoint
$c = Get-Pixel @p
Check 'Windows switched dark and back to light: still dark' (Near $c '#161A19') $c
Select-Rows 'random-bytes.png'
Start-Sleep 2
Save-Shot '14-dark-preview-error' | Out-Null
Select-Rows 'photo.png'
Start-Sleep 2
Save-Shot '14-dark-main' | Out-Null
$row = Get-RowElements | Where-Object { $_.Current.Name -match 'Good\\photo\.png' } | Select-Object -First 1
$r = $row.Current.BoundingRectangle
# brightest pixel across the name text: light text on the dark selection
$bright = (0..120 | ForEach-Object { Get-Pixel ([int]($r.Left + 50 + $_)) ([int]($r.Top + $r.Height / 2)) } | ForEach-Object { [Convert]::ToInt32($_.Substring(1, 2), 16) } | Measure-Object -Maximum).Maximum
Check 'selected file name is light on the dark selection' ($bright -gt 180) "max red $bright"
Check 'still running after the Windows theme switches' (-not (Test-Crashed))

# ---------- minimum size: toolbar overflow ----------
# A toolbar button counts only if it is inside the toolbar and not covered by the search box.
$visible = {
    param($n)
    $bar = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::ToolBar)))[0]
    $e = if ($n -eq 'About') { Find-El 'AboutButton' } else { Find-El $n $CT::Button $bar }
    $search = (Find-El 'SearchBox').Current.BoundingRectangle
    $e -and -not $e.Current.IsOffscreen -and $e.Current.BoundingRectangle.Width -gt 0 -and ($n -eq 'About' -or $e.Current.BoundingRectangle.Right -le $search.Left)
}
Set-WindowSize 1400 760
Check 'default size: every toolbar button visible' ((& $visible 'Refresh') -and (& $visible 'Rename') -and (& $visible 'Batch rename…') -and (& $visible 'About'))
Set-WindowSize 960 560
Save-Shot '14-dark-narrow' | Out-Null
$g = (Find-El 'FileGrid' $CT::DataGrid).Current.BoundingRectangle; $pv = (Find-El 'Preview').Current.BoundingRectangle; $wr = (Get-MainWindow).Current.BoundingRectangle
Check 'narrow: preview fits inside the window' ($pv.Right -le $wr.Right) "preview right $($pv.Right), window right $($wr.Right)"
Check 'narrow: Move, Copy, Delete and Undo stay on the toolbar' ((& $visible 'Move to…') -and (& $visible 'Copy to…') -and (& $visible 'Delete') -and (& $visible 'Undo'))
# ---------- welcome (first run) ----------
Reset-Data
Start-App
Save-Shot '14-dark-welcome' | Out-Null
Check 'welcome shows the suggested folders' ([bool](Wait-Until { Find-El 'Downloads' $CT::Button } 10))
Stop-App
