# PLANO section 6: clean-up filters (duplicates, large, old), rules applied on request, sorting into year/month folders,
# OpenDocument/RTF/old Office/SVG previews, Portuguese, and staying in the notification area.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
Add-Type -AssemblyName PresentationCore, WindowsBase
$r = 'C:\p6'
$in = "$r\Inbox"
Remove-Item $r -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$in\copies", "$r\Docs", "$r\Photos", "$r\ByDate" | Out-Null

# duplicates: two identical files (the older one is kept), one of the same size with other bytes
$bytes = New-Object byte[] 50000; (New-Object Random 5).NextBytes($bytes)
[IO.File]::WriteAllBytes("$in\holiday.bin", $bytes); (Get-Item "$in\holiday.bin").LastWriteTime = '2020-05-01'
[IO.File]::WriteAllBytes("$in\copies\holiday (1).bin", $bytes)
$bytes[0] = $bytes[0] -bxor 1; [IO.File]::WriteAllBytes("$in\lookalike.bin", $bytes)
fsutil file createnew "$in\disk.iso" (120MB) | Out-Null
Set-Content "$in\plain.txt" 'old notes'; (Get-Item "$in\plain.txt").LastWriteTime = '2019-03-10'
'a', 'b' | ForEach-Object { Set-Content "$in\bill-$_.pdf" "%PDF-1.4 $_" }
# a photo taken on 15 July 2021 (EXIF), saved today
$pixels = New-Object byte[] (64 * 64 * 3)
$bmp = [Windows.Media.Imaging.BitmapSource]::Create(64, 64, 96, 96, [Windows.Media.PixelFormats]::Bgr24, $null, $pixels, 64 * 3)
$meta = New-Object Windows.Media.Imaging.BitmapMetadata 'jpg'
$meta.DateTaken = (Get-Date '2021-07-15 10:30').ToString()
$enc = New-Object Windows.Media.Imaging.JpegBitmapEncoder
$enc.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp, $null, $meta, $null))
$fs = [IO.File]::Create("$in\cat.jpg"); $enc.Save($fs); $fs.Dispose()

function Write-Settings($Rules, [switch]$Tray, [string]$Language = 'en') {
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    $s = @{ ScanFolders = @($in); Destinations = @("$r\Docs", "$r\Photos"); CloseToTray = [bool]$Tray; Rules = @($Rules) }
    if ($Language) { $s.Language = $Language }
    $s | ConvertTo-Json -Depth 5 | Set-Content "$DataDir\settings.json" -Encoding UTF8
}
function Names { @(Get-Rows | ForEach-Object { Split-Path $_ -Leaf } | Sort-Object) -join ',' }
function Pick-Cleanup([string]$Name) {
    (Find-El $Name $CT::ListItem).GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 1.5
}
function Selected-Names {
    @(Get-RowElements | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected } |
        ForEach-Object { Split-Path $_.Current.Name -Leaf } | Sort-Object) -join ','
}
# A menu item in an open context menu (a separate popup window of the app).
function Click-MenuItem([string]$Name) {
    $item = Wait-Until { foreach ($w in $AE::RootElement.FindAll($Scope::Children, (Prop $AE::ProcessIdProperty (Get-App).Id))) {
            $m = Find-El $Name $CT::MenuItem $w; if ($m) { return $m } } } 5
    if (-not $item) { return "MENU ITEM NOT FOUND: $Name" }
    $invoke = $null
    if ($item.TryGetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern, [ref]$invoke)) { $invoke.Invoke() } else { Click-El $item }
    Start-Sleep 1
}

Write-Settings -Rules @(@{ Category = $null; Extensions = 'pdf'; FromFolder = $null; Destination = "$r\Docs" })
Start-App
$all = Names
"listed: $all"

# --- clean up: duplicates ---
Pick-Cleanup 'Duplicates'
Wait-Until { (Names) -eq 'holiday (1).bin,holiday.bin' } 15 | Out-Null
Check 'duplicates: only the two identical files (not the same-size lookalike)' ((Names) -eq 'holiday (1).bin,holiday.bin') (Names)
Invoke-Button 'Select extra copies' | Out-Null
Check 'select extra copies keeps the older one' ((Selected-Names) -eq 'holiday (1).bin') (Selected-Names)
Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 2
Check 'extra copy went to the Recycle Bin, original kept' (-not (Test-Path "$in\copies\holiday (1).bin") -and (Test-Path "$in\holiday.bin")) (Show-Dialog)
Wait-Until { (Names) -eq '' } 10 | Out-Null
Check 'no duplicates left after deleting the copy' ((Names) -eq '') (Names)
Invoke-Button 'Undo' | Out-Null; Start-Sleep 2
Check 'undo brings the copy back' (Test-Path "$in\copies\holiday (1).bin")
Wait-Until { (Names) -eq 'holiday (1).bin,holiday.bin' } 15 | Out-Null
Check 'and it is a duplicate again' ((Names) -eq 'holiday (1).bin,holiday.bin') (Names)

# --- large and old files; clicking the chosen filter again shows everything ---
Pick-Cleanup 'Large files (100 MB+)'
Check 'large files: only the 120 MB one' ((Names) -eq 'disk.iso') (Names)
Pick-Cleanup 'Not changed in 90 days'
Check 'old files: only the one from 2019 and 2020' ((Names) -eq 'holiday.bin,plain.txt') (Names)
Click-El (Find-El 'Not changed in 90 days' $CT::ListItem); Start-Sleep 1
Check 'clicking the filter again shows every file' ((Names) -eq $all) (Names)

# --- rules (one already saved: PDFs go to Docs) ---
Check 'saved rule shown in the sidebar' ([bool](Find-El '.pdf → Docs'))
Invoke-Button 'Apply rules' | Out-Null
$msg = Show-Dialog
Check 'apply rules says what will move' ($msg -match '2 file' -and $msg -match '2 to Docs') $msg
Answer-Dialog 'Yes' | Out-Null; Start-Sleep 2
Check 'rule moved both PDFs to Docs' ((Test-Path "$r\Docs\bill-a.pdf") -and (Test-Path "$r\Docs\bill-b.pdf") -and -not (Test-Path "$in\bill-a.pdf")) (Show-Dialog)
Invoke-Button 'Undo' | Out-Null; Start-Sleep 2
Check 'one undo puts every file back' ((Test-Path "$in\bill-a.pdf") -and (Test-Path "$in\bill-b.pdf")) (Show-Dialog)
Invoke-Button 'Add rule' | Out-Null
$dialog = Wait-Until { Get-Dialog } 5
Invoke-Button 'Save' $dialog | Out-Null
$broad = Show-Dialog
Check 'a rule that would move everything is refused' ($broad -match 'every file') $broad
Answer-Dialog 'OK' | Out-Null
Set-Text 'ExtensionsBox' 'txt' $dialog | Out-Null
Invoke-Button 'Save' $dialog | Out-Null; Start-Sleep 1
Check 'new rule added and saved' ([bool](Find-El '.txt → Docs') -and ((Get-Content "$DataDir\settings.json" -Raw) -match '"Extensions":\s*"txt"')) (Show-Dialog)
Invoke-Button 'Remove rule' | Out-Null; Start-Sleep 0.5
Check 'remove rule' (-not (Find-El '.pdf → Docs') -and [bool](Find-El '.txt → Docs'))

# --- sort into year/month folders (photo by the day it was taken, others by last change) ---
Select-Rows 'cat.jpg', 'plain.txt'
Click-El (Get-RowElements | Where-Object { $_.Current.Name -like '*\cat.jpg' } | Select-Object -First 1) -Right
Click-MenuItem 'Sort into year and month folders…' | Out-Null
Complete-FileDialog "$r\ByDate" | Out-Null
Wait-Until { Test-Path "$r\ByDate\2019\03\plain.txt" } 10 | Out-Null
Check 'photo sorted by the date it was taken' (Test-Path "$r\ByDate\2021\07\cat.jpg") "$(Get-ChildItem "$r\ByDate" -Recurse -File | ForEach-Object FullName) $(Show-Dialog)"
Check 'other file sorted by its last change' (Test-Path "$r\ByDate\2019\03\plain.txt")
Invoke-Button 'Undo' | Out-Null; Start-Sleep 2
Check 'undo puts them back' ((Test-Path "$in\cat.jpg") -and (Test-Path "$in\plain.txt"))
Check 'no crash' (-not (Test-Crashed)) (Show-Dialog)
Stop-App

# --- previews: OpenDocument, RTF and old Office through Windows, SVG ---
function Preview-Text {
    $p = Find-El 'Preview'
    $parts = foreach ($e in $p.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        $tp = $null
        if ($e.TryGetCurrentPattern([System.Windows.Automation.TextPattern]::Pattern, [ref]$tp)) { $tp.DocumentRange.GetText(2000) }
        elseif ($e.Current.ControlType -eq $CT::Text) { $e.Current.Name }
        elseif ($e.Current.ControlType -eq $CT::DataGrid) { 'grid' }
    }
    ($parts | Where-Object { $_ }) -join ' | '
}
Set-Settings -Folders 'C:\data\Good', 'C:\data\Broken'
Start-App
foreach ($case in @(
        @('letter.odt', 'Letter title', 'Dear  friend,\tthanks'),
        @('deck.odp', 'Slide 1', 'Opening slide'),
        @('sheet.ods', 'grid', 'Item'),
        @('note.rtf', 'Hello from RTF', 'Second line'))) {
    Select-Rows $case[0]; Start-Sleep 3
    $t = Preview-Text
    Check "preview $($case[0])" ($t.Contains($case[1]) -and $t -match $case[2].Replace('\t', '\s+')) ($t.Substring(0, [Math]::Min(300, $t.Length)))
}
Select-Rows 'sheet.ods'; Start-Sleep 2
$grid = (Find-El 'Preview').FindFirst($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::DataGrid))
$rows = $grid.GetCurrentPattern([System.Windows.Automation.GridPattern]::Pattern).Current
Check 'spreadsheet with a million "repeated" empty rows shows just its 2 rows and 2 columns' ($rows.RowCount -eq 2 -and $rows.ColumnCount -eq 2) "rows=$($rows.RowCount) columns=$($rows.ColumnCount)"
Select-Rows 'logo.svg'
$red = Wait-Until {
    $b = (Find-El 'Preview').Current.BoundingRectangle
    foreach ($fy in 0.55, 0.65, 0.75) {
        $bmp = New-Object System.Drawing.Bitmap 1, 1; $g = [System.Drawing.Graphics]::FromImage($bmp)
        $g.CopyFromScreen([int]($b.Left + $b.Width / 2), [int]($b.Top + $b.Height * $fy), 0, 0, (New-Object System.Drawing.Size 1, 1))
        $c = $bmp.GetPixel(0, 0); $g.Dispose(); $bmp.Dispose()
        if ($c.R -gt 230 -and $c.G -lt 30 -and $c.B -lt 30) { return $true }
    }
} 15
Save-Shot '18-svg' | Out-Null
Check 'SVG preview shows the picture (and its script did not hide it)' ([bool]$red) (Preview-Text)
foreach ($n in 'random-bytes.doc', 'random-bytes.xls', 'random-bytes.odt', 'random-bytes.ods', 'random-bytes.svg') {
    Select-Rows $n; Start-Sleep 3
    Check "broken $n : explained, no crash" (-not (Test-Crashed) -and (Preview-Text) -match 'damaged|reader|No preview|preview') "$(Preview-Text) $(Show-Dialog)"
    if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
}
Stop-App

# --- Portuguese ---
$en = [xml](Get-Content C:\Ordexa\src\Ordexa.App\Resources\Strings.en.xaml -Raw -Encoding UTF8)
$pt = [xml](Get-Content C:\Ordexa\src\Ordexa.App\Resources\Strings.pt-BR.xaml -Raw -Encoding UTF8)
$x = 'http://schemas.microsoft.com/winfx/2006/xaml'
$enKeys = @{}; foreach ($s in $en.ResourceDictionary.String) { $enKeys[$s.GetAttribute('Key', $x)] = $s.InnerText }
$ptKeys = @{}; foreach ($s in $pt.ResourceDictionary.String) { $ptKeys[$s.GetAttribute('Key', $x)] = $s.InnerText }
$missing = @($enKeys.Keys | Where-Object { -not $ptKeys.ContainsKey($_) })
$extra = @($ptKeys.Keys | Where-Object { -not $enKeys.ContainsKey($_) })
$holes = @($enKeys.Keys | Where-Object { $ptKeys.ContainsKey($_) } | Where-Object {
        (([regex]::Matches($enKeys[$_], '\{\d') | ForEach-Object Value | Sort-Object -Unique) -join '') -ne (([regex]::Matches($ptKeys[$_], '\{\d') | ForEach-Object Value | Sort-Object -Unique) -join '') })
Check 'Portuguese has every English text, with the same {0} {1} placeholders' ($missing.Count -eq 0 -and $extra.Count -eq 0 -and $holes.Count -eq 0) "missing=$($missing -join ',') extra=$($extra -join ',') placeholders=$($holes -join ',')"
Write-Settings -Language 'pt-BR'
Start-App
Check 'Portuguese: toolbar and sidebar translated' ([bool](Find-El 'Atualizar' $CT::Button) -and [bool](Find-El 'FAXINA') -and [bool](Find-El 'Todos os arquivos' $CT::ListItem)) "$(@((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Button)) | Select-Object -First 8 | ForEach-Object { $_.Current.Name }) -join ', ')"
Select-Rows 'plain.txt'
Invoke-Button 'Renomear' | Out-Null
$d = Wait-Until { Get-Dialog } 5
Set-Text 'ValueBox' 'con.txt' $d | Out-Null; Start-Sleep 0.5
$err = (Find-El 'ErrorText' $null $d).Current.Name
Check 'Portuguese: messages from the file rules too' ($err -match 'reservado') $err
Answer-Dialog 'Cancelar' | Out-Null
Check 'Portuguese: no crash' (-not (Test-Crashed)) (Show-Dialog)
Stop-App

# --- notification area ---
Write-Settings -Tray
Start-App
$pid1 = (Get-App).Id
(Get-MainWindow).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep 2
Check 'closing the window keeps Ordexa running in the notification area' ((Get-App) -and (Get-App).Id -eq $pid1 -and -not (Get-MainWindow)) "alive=$([bool](Get-App)) window=$([bool](Get-MainWindow))"
1..3 | ForEach-Object { Set-Content "$in\new-$_.txt" "arrived $_" }
# Windows notifications are not visible to UI Automation: the screenshot (taken after the 10 s gathering pause) shows it.
Start-Sleep 13
Save-Shot '18-notification-new-files' | Out-Null
"info: notification for the new files -> see shots\18-notification-new-files.png (expected: '3 new file(s) in Inbox')"
Start-Process $Exe; $back = Wait-Until { Get-MainWindow } 10
Check 'starting Ordexa again shows the hidden window' ([bool]$back -and @(Get-Process Ordexa).Count -eq 1) "processes=$(@(Get-Process Ordexa).Count)"
Check 'the new files are listed' ((Names) -match 'new-1.txt,new-2.txt,new-3.txt')

# the icon's menu: Start with Windows, Exit (found through the taskbar, like a person would)
# New icons sit in the "Show hidden icons" flyout; the WinForms menu is found across the desktop (UI Automation gives it no process).
function Find-TrayIcon { @($AE::RootElement.FindAll($Scope::Descendants, (Prop $AE::ClassNameProperty 'SystemTray.NormalButton'))) | Where-Object { $_.Current.Name -eq 'Ordexa' } | Select-Object -First 1 }
function Open-TrayMenu {
    $icon = Find-TrayIcon
    if (-not $icon) {
        $chevron = $AE::RootElement.FindFirst($Scope::Descendants, (Prop $AE::NameProperty 'Show Hidden Icons'))
        if ($chevron) { $chevron.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1.5 }
        $icon = Wait-Until { Find-TrayIcon } 5
    }
    if ($icon) { Click-El $icon -Right; Start-Sleep 1.5 }
    [bool]$icon
}
function Click-TrayItem([string]$Name) {
    $item = Wait-Until { $AE::RootElement.FindFirst($Scope::Descendants, (Prop $AE::NameProperty $Name)) } 5
    if ($item) { Click-El $item; Start-Sleep 1 } else { "TRAY MENU ITEM NOT FOUND: $Name" }
}
Check 'icon in the notification area' (Open-TrayMenu)
Click-TrayItem 'Start with Windows' | Out-Null
$run = (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue).Ordexa
Check 'Start with Windows writes the sign-in entry' ($run -match 'Ordexa\.exe" --tray') "$run"
Open-TrayMenu | Out-Null
Click-TrayItem 'Start with Windows' | Out-Null
Check 'and removes it again' (-not (Get-ItemProperty 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run' -ErrorAction SilentlyContinue).Ordexa)
Open-TrayMenu | Out-Null
Click-TrayItem 'Exit' | Out-Null
Wait-Until { -not (Get-App) } 10 | Out-Null
Check 'Exit in the icon menu quits' (-not (Get-App))

# started at sign-in: hidden, and the next start shows it
Start-Process $Exe -ArgumentList '--tray'; Start-Sleep 5
Check 'started with --tray: running, no window' ((Get-App) -and -not (Get-MainWindow))
# hidden from the start, the folders are still watched: a new file brings a notice (photographed in the notification centre)
Set-Content "$in\at-sign-in.txt" 'x'
Start-Sleep 13
Start-Process 'ms-actioncenter:'; Start-Sleep 3
Save-Shot '18-notification-started-hidden' | Out-Null
[System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
"info: started hidden -> see shots\18-notification-started-hidden.png (expected: '1 new file(s) in Inbox')"
Start-Process $Exe; $shown = Wait-Until { Get-MainWindow } 10
Check 'then opening Ordexa shows it' ([bool]$shown -and @(Get-Process Ordexa).Count -eq 1)
Check 'with the file that arrived while hidden' ((Names) -match 'at-sign-in.txt')
Check 'no crash at the end' (-not (Test-Crashed)) (Show-Dialog)
Stop-App
Remove-Item $r -Recurse -Force -ErrorAction SilentlyContinue
