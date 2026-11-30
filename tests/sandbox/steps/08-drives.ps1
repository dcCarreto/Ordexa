# Other drives: cross-volume move/undo, a full disk, Recycle Bin on another drive, a drive removed while in use.
function New-Vhd([string]$Path, [int]$MB, [string]$Letter) {
    Remove-Item $Path -Force -ErrorAction SilentlyContinue
    "create vdisk file=$Path maximum=$MB type=fixed`nselect vdisk file=$Path`nattach vdisk`ncreate partition primary`nformat fs=ntfs quick label=T$Letter`nassign letter=$Letter" |
        Set-Content C:\work\dp.txt -Encoding ASCII
    diskpart /s C:\work\dp.txt | Out-Null
    Test-Path "${Letter}:\"
}
function Remove-Vhd([string]$Path) {
    "select vdisk file=$Path`ndetach vdisk" | Set-Content C:\work\dp.txt -Encoding ASCII
    diskpart /s C:\work\dp.txt | Out-Null
}
Stop-App
Remove-Vhd C:\work\other.vhdx; Remove-Vhd C:\work\tiny.vhdx
Check 'other drive V: ready' (New-Vhd C:\work\other.vhdx 300 'V')
Check 'tiny drive T: ready' (New-Vhd C:\work\tiny.vhdx 20 'T')

$src = 'C:\vol'
Remove-Item $src -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $src, 'V:\Photos' | Out-Null
fsutil file createnew "$src\big.bin" (60MB) | Out-Null       # does not fit on T:
fsutil file createnew "$src\medium.bin" (25MB) | Out-Null
Set-Content "$src\note.txt" 'hello'
Set-Content 'V:\Photos\holiday.txt' 'on the other drive'
Set-Settings -Folders $src, 'V:\Photos' -Destinations 'V:\Sorted', 'T:\Full'
Start-App

# --- cross-volume move and undo ---
Select-Rows 'medium.bin'
(Find-El 'Move selected files here' $CT::Button).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Answer-Dialog 'Yes' | Out-Null   # "V:\Sorted does not exist. Create it?"
Wait-Until { Test-Path 'V:\Sorted\medium.bin' } 20 | Out-Null; Start-Sleep 1
Check 'moved to another drive' ((Test-Path 'V:\Sorted\medium.bin') -and -not (Test-Path "$src\medium.bin")) (Show-Dialog)
Invoke-Button 'Undo' | Out-Null
Wait-Until { Test-Path "$src\medium.bin" } 20 | Out-Null; Start-Sleep 1
Check 'undo brings it back across drives' ((Test-Path "$src\medium.bin") -and -not (Test-Path 'V:\Sorted\medium.bin')) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- full disk: copy and move a file that does not fit ---
$buttons = @(Get-MainWindow | ForEach-Object { $_.FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Button)) } | Where-Object { $_.Current.HelpText -eq 'Copy selected files here' })
$copyToT = $buttons[1]; $moveToT = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Button)) | Where-Object { $_.Current.HelpText -eq 'Move selected files here' })[1]
Select-Rows 'big.bin'
$copyToT.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Answer-Dialog 'Yes' | Out-Null   # create T:\Full
Wait-Until { Get-Dialog } 30 | Out-Null
$msg = Show-Dialog
Check 'disk full on copy: explained' ($msg -match 'not enough space|disk' ) $msg
Answer-Dialog 'OK' | Out-Null
Check 'no partial copy left on the full drive' (-not (Test-Path 'T:\Full\big.bin')) "$(Get-ChildItem T:\Full -ErrorAction SilentlyContinue | ForEach-Object { "$($_.Name)=$($_.Length)" })"
Check 'source intact after failed copy' ((Get-Item "$src\big.bin").Length -eq 60MB)
Select-Rows 'big.bin'
$moveToT.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Wait-Until { Get-Dialog } 30 | Out-Null
$msg = Show-Dialog
Check 'disk full on move: explained' ($msg -match 'not enough space|disk') $msg
Answer-Dialog 'OK' | Out-Null
Check 'no partial file after failed move' (-not (Test-Path 'T:\Full\big.bin'))
Check 'source intact after failed move' ((Get-Item "$src\big.bin" -ErrorAction SilentlyContinue).Length -eq 60MB)

# --- delete on the other drive, undo from that drive's Recycle Bin ---
Select-Rows 'holiday.txt'
Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1.5
Check 'recycled on V:' (-not (Test-Path 'V:\Photos\holiday.txt')) (Show-Dialog)
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
Check 'restored on V:' ((Get-Content 'V:\Photos\holiday.txt' -ErrorAction SilentlyContinue) -eq 'on the other drive') (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- the drive disappears while the app is open (USB stick pulled out) ---
Select-Rows 'holiday.txt'; Start-Sleep 1   # its preview is open
Remove-Vhd C:\work\other.vhdx
Start-Sleep 4
Check 'drive removed: no crash' (-not (Test-Crashed)) (Show-Dialog)
# shortcut (known): Windows sends no file events when a volume vanishes, so its files stay listed until Refresh.
Invoke-Button 'Refresh' | Out-Null; Start-Sleep 2
Check 'refresh with a missing drive: no crash' (-not (Test-Crashed)) (Show-Dialog)
$rows = @(Get-Rows)
Check 'after refresh the missing drive''s files are gone' (-not ($rows | Where-Object { $_ -like 'V:*' })) "rows=$($rows -join ',')"
$missing = Find-El 'Folder not found' $CT::Text
Check 'destination on the missing drive is marked' ([bool]$missing)
Select-Rows 'note.txt'
(Find-El 'Move selected files here' $CT::Button).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep 1
$msg = Show-Dialog
Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1
$msg2 = Show-Dialog
Check 'moving to a destination on the missing drive: explained' (-not (Test-Crashed) -and (Test-Path "$src\note.txt")) "$msg / $msg2"
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Save-Shot '08-drives'
Stop-App
Remove-Vhd C:\work\tiny.vhdx
