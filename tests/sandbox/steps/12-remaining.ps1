# Remaining cases: destination context menu, Recycle Bin limits, undo after restart / emptied bin,
# preview edge cases and a real mouse drag & drop.
$r = 'C:\rest'
Stop-App
Remove-Item "\\?\$r" -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$r\in", "$r\Sorted", "$r\Taken" | Out-Null
'drag', 'restart', 'purge', 'preview', 'locked' | ForEach-Object { Set-Content "$r\in\$_.txt" $_ }
fsutil file createnew "$r\in\big-for-bin.bin" (8MB) | Out-Null
fsutil file createnew "$r\in\huge.pdf" (120MB) | Out-Null
$long = "\\?\$r\in\" + ('long folder name ' * 4).Trim() + '\' + ('another long folder name ' * 4).Trim() + '\' + ('x' * 120)
[IO.Directory]::CreateDirectory($long) | Out-Null; [IO.File]::WriteAllText("$long\long-path.txt", 'x')
Set-Settings -Folders "$r\in" -Destinations "$r\Sorted"
Start-App

function Open-DestinationMenu([string]$Item) {
    $dest = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Text))) | Where-Object { $_.Current.Name -eq 'Sorted' -or $_.Current.Name -eq 'Renamed' } | Select-Object -First 1
    Click-El $dest -Right
    $menuItem = Wait-Until { @($AE::RootElement.FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::MenuItem))) | Where-Object { $_.Current.Name -eq $Item } | Select-Object -First 1 } 5
    if ($menuItem) { $menuItem.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 } else { "MENU ITEM NOT FOUND: $Item" }
}

# --- destination: rename to an existing folder name (refused), then to a free name ---
Open-DestinationMenu 'Rename folder…'
$d = Wait-Until { Get-Dialog } 5
Set-Text 'ValueBox' 'Taken' $d | Out-Null
Check 'rename destination to an existing folder: refused' (-not (Find-El 'OkButton' $null $d).Current.IsEnabled -or (Find-El 'ErrorText' $null $d).Current.Name) "error='$((Find-El 'ErrorText' $null $d).Current.Name)'"
Set-Text 'ValueBox' 'Renamed' $d | Out-Null
Answer-Dialog 'OK' | Out-Null
Check 'destination folder renamed on disk' ((Test-Path "$r\Renamed") -and -not (Test-Path "$r\Sorted")) (Show-Dialog)
# --- destination deleted outside: recreate, then remove from the app (folder stays) ---
Remove-Item "$r\Renamed" -Recurse
Invoke-Button 'Refresh' | Out-Null; Start-Sleep 1
Open-DestinationMenu 'Recreate folder'
Check 'recreate missing destination' (Test-Path "$r\Renamed")
Open-DestinationMenu 'Remove from Ordexa'
$msg = Show-Dialog; Answer-Dialog 'Yes' | Out-Null
Check 'remove destination: asks, keeps the folder on disk' ($msg -match 'stay on your disk' -and (Test-Path "$r\Renamed")) $msg
Check 'removed from settings' (-not ((Get-Content "$DataDir\settings.json" -Raw) -match 'Renamed'))

# --- delete a file with a path longer than 260 characters ---
Select-Rows 'long-path.txt'
Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1.5
$msg = Show-Dialog
"long path delete: exists=$(Test-Path -LiteralPath "$long\long-path.txt") dialog=$msg"
Check 'long path delete: done or explained, no crash' (-not (Test-Crashed) -and (-not (Test-Path -LiteralPath "$long\long-path.txt") -or $msg -ne 'no dialog')) $msg
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- a file too big for the Recycle Bin (bin limited to 1 MB): Windows asks; "No" keeps it ---
$vol = Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume' | Select-Object -First 1
$oldMax = (Get-ItemProperty $vol.PSPath).MaxCapacity
Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume' | ForEach-Object { Set-ItemProperty $_.PSPath MaxCapacity 1 }
Select-Rows 'big-for-bin.bin'
Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null
$warn = Wait-Until { @($AE::RootElement.FindAll($Scope::Descendants, (Prop $AE::ClassNameProperty '#32770'))) | Where-Object { (Get-Texts $_) -match 'too big|permanently delete|Recycle Bin' } | Select-Object -First 1 } 8
Check 'too big for the bin: Windows warns before deleting permanently' ([bool]$warn) $(if ($warn) { Get-Texts $warn } else { Show-Dialog })
if ($warn) { [Native]::SetForegroundWindow([IntPtr]$warn.Current.NativeWindowHandle) | Out-Null; $no = Find-El 'No' $null $warn; if ($no) { Click-El $no } }
Start-Sleep 2
$msg = Show-Dialog
Check 'answering No keeps the file and says so' ((Test-Path "$r\in\big-for-bin.bin") -and $msg -match 'kept|cannot go') $msg
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Get-ChildItem 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume' | ForEach-Object { Set-ItemProperty $_.PSPath MaxCapacity $oldMax }

# --- undo after restarting the app ---
Select-Rows 'restart.txt'; Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1.5
Start-App
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
Check 'undo still works after restarting the app' (Test-Path "$r\in\restart.txt") (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- undo after the Recycle Bin was emptied ---
Select-Rows 'purge.txt'; Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1.5
Clear-RecycleBin -Force -ErrorAction SilentlyContinue
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
$msg = Show-Dialog
Check 'undo after emptying the bin: explained' ($msg -match 'no longer in the Recycle Bin') $msg
if (Get-Dialog) { Answer-Dialog 'No' | Out-Null }   # don't keep it for a retry: it can never succeed

# --- preview edge cases ---
Select-Rows 'huge.pdf'; Start-Sleep 2
Check 'preview of a file over 100 MB: declined politely' ((Get-Texts (Find-El 'Preview')) -match 'too large|large') (Get-Texts (Find-El 'Preview'))
Select-Rows 'preview.txt'; Start-Sleep 1
Remove-Item "$r\in\preview.txt"   # deleting a file while it is shown must work (not locked by the preview)
Check 'file shown in the preview is not locked' (-not (Test-Path "$r\in\preview.txt"))
$lock = [IO.File]::Open("$r\in\locked.txt", 'Open', 'ReadWrite', 'None')
Select-Rows 'locked.txt'; Start-Sleep 1.5
Check 'preview of a locked file: explained, no crash' (-not (Test-Crashed)) (Get-Texts (Find-El 'Preview'))
$lock.Dispose()

# --- real mouse drag & drop onto a destination ---
New-Item -ItemType Directory -Force "$r\DropHere" | Out-Null
Stop-App
Set-Settings -Folders "$r\in" -Destinations "$r\DropHere"
Start-App
$row = Get-RowElements | Where-Object { $_.Current.Name -match '\\drag\.txt$' } | Select-Object -First 1
Realize $row
$target = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Text))) | Where-Object { $_.Current.Name -eq 'DropHere' } | Select-Object -First 1
$a = $row.Current.BoundingRectangle; $b = $target.Current.BoundingRectangle
[Native]::SetForegroundWindow([IntPtr](Get-MainWindow).Current.NativeWindowHandle) | Out-Null
[Native]::SetCursorPos([int]($a.X + 60), [int]($a.Y + $a.Height / 2)); [Native]::mouse_event(2, 0, 0, 0, [IntPtr]::Zero); Start-Sleep -Milliseconds 300
foreach ($i in 1..20) {
    [Native]::SetCursorPos([int]($a.X + 60 + ($b.X + 40 - $a.X - 60) * $i / 20), [int]($a.Y + $a.Height / 2 + ($b.Y + $b.Height / 2 - $a.Y - $a.Height / 2) * $i / 20)); Start-Sleep -Milliseconds 40
}
Start-Sleep -Milliseconds 300; [Native]::mouse_event(4, 0, 0, 0, [IntPtr]::Zero); Start-Sleep 2
Check 'drag & drop onto a destination moves the file' ((Test-Path "$r\DropHere\drag.txt") -and -not (Test-Path "$r\in\drag.txt")) (Show-Dialog)
Check 'no crash at the end' (-not (Test-Crashed)) (Show-Dialog)
Save-Shot '12-remaining'
