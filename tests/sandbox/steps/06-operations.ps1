# Move / copy / conflicts / locked and read-only files / rename / delete / undo, driven through the UI.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
$ops = 'C:\ops'
Remove-Item $ops -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$ops\Inbox", "$ops\Sorted" | Out-Null
'a', 'b', 'c', 'locked', 'readonly', 'keep', 'twin' | ForEach-Object { Set-Content "$ops\Inbox\$_.txt" "inbox $_" }
Set-Content "$ops\Sorted\b.txt" 'sorted b'; Set-Content "$ops\Sorted\c.txt" 'sorted c'
(Get-Item "$ops\Inbox\readonly.txt").IsReadOnly = $true
Set-Settings -Folders "$ops\Inbox" -Destinations "$ops\Sorted"
Start-App
function Buttons { 'Move to…', 'Rename', 'Delete' | ForEach-Object { "$_=$((Find-El $_ $CT::Button).Current.IsEnabled)" } }
function Inbox { (Get-ChildItem "$ops\Inbox" -File | ForEach-Object Name) -join ',' }
function Sorted { (Get-ChildItem "$ops\Sorted" -File | ForEach-Object Name) -join ',' }

# --- selection state matches the screen ---
$selected = @(Get-RowElements | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected })
Check 'nothing selected at start' ($selected.Count -eq 0) "selected=$($selected.Count) $(Buttons)"
Select-Rows 'a.txt'
Check 'buttons enabled with a selection' ((Buttons) -notcontains 'Delete=False') "$(Buttons)"

# --- move with no conflict ---
Invoke-Button 'Move selected files here' | Out-Null; Start-Sleep 1
Check 'move a.txt' ((Test-Path "$ops\Sorted\a.txt") -and -not (Test-Path "$ops\Inbox\a.txt")) "inbox=$(Inbox) sorted=$(Sorted)"

# --- conflicts: skip, keep both, replace ---
Select-Rows 'b.txt'; Invoke-Button 'Move selected files here' | Out-Null
Answer-Dialog 'Skip'
Check 'skip keeps both files in place' ((Get-Content "$ops\Sorted\b.txt") -eq 'sorted b' -and (Test-Path "$ops\Inbox\b.txt"))
Select-Rows 'b.txt'; Invoke-Button 'Move selected files here' | Out-Null
Answer-Dialog 'Keep both'
Check 'keep both -> "b (1).txt"' ((Get-Content "$ops\Sorted\b (1).txt" -ErrorAction SilentlyContinue) -eq 'inbox b') "sorted=$(Sorted)"
Select-Rows 'c.txt'; Invoke-Button 'Move selected files here' | Out-Null
Answer-Dialog 'Replace'
Check 'replace puts the new file in place' ((Get-Content "$ops\Sorted\c.txt") -eq 'inbox c') "sorted=$(Sorted)"
Check 'no temporary files left' (-not (Get-ChildItem $ops -Recurse -Filter '*.ordexa-*'))

# --- undo the replace: new file back to Inbox, old one back from the Recycle Bin ---
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
Check 'undo replace' ((Get-Content "$ops\Inbox\c.txt" -ErrorAction SilentlyContinue) -eq 'inbox c' -and (Get-Content "$ops\Sorted\c.txt" -ErrorAction SilentlyContinue) -eq 'sorted c') "inbox=$(Inbox) sorted=$(Sorted) $(Show-Dialog)"
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- locked file (open in another program) ---
$lock = [IO.File]::Open("$ops\Inbox\locked.txt", 'Open', 'Read', 'None')
Select-Rows 'locked.txt'; Invoke-Button 'Move selected files here' | Out-Null; Start-Sleep 1
$msg = Show-Dialog
Check 'locked file: error shown, file kept' ($msg -match 'locked' -and (Test-Path "$ops\Inbox\locked.txt")) $msg
Answer-Dialog 'OK' | Out-Null
Select-Rows 'locked.txt'; Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1
$msg = Show-Dialog
Check 'locked file: delete explained' ($msg -ne 'no dialog' -and (Test-Path "$ops\Inbox\locked.txt")) $msg
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
$lock.Dispose()

# --- read-only file: recycle, undo, permanent delete ---
Select-Rows 'readonly.txt'; Invoke-Button 'Delete' | Out-Null; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1
Check 'read-only file goes to the Recycle Bin' (-not (Test-Path "$ops\Inbox\readonly.txt")) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Focus-Row 'keep.txt'; Send-Keys '^z'; Start-Sleep 1.5 # keyboard shortcut, with the grid focused by a real click
Check 'undo (Ctrl+Z) restores read-only file' (Test-Path "$ops\Inbox\readonly.txt") (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Focus-Row 'readonly.txt'; Send-Keys '+{DEL}'
$msg = Show-Dialog; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1
Check 'permanent delete asks with a warning' ($msg -match 'cannot be undone') $msg
Check 'read-only file permanently deleted' (-not (Test-Path "$ops\Inbox\readonly.txt")) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- cancel at the confirmation: nothing happens ---
Focus-Row 'keep.txt'; Send-Keys '{DEL}'
Answer-Dialog 'No' | Out-Null
Check 'cancelled delete keeps the file' (Test-Path "$ops\Inbox\keep.txt")

# --- rename (F2): validation messages, case-only change, existing name ---
function Try-Rename([string]$File, [string]$NewName) {
    Focus-Row $File; Send-Keys '{F2}'
    $d = Wait-Until { Get-Dialog } 5
    if (-not $d) { return "no rename dialog for $File" }
    Set-Text 'ValueBox' $NewName $d | Out-Null
    $err = (Find-El 'ErrorText' $null $d).Current.Name
    $ok = (Find-El 'OkButton' $null $d).Current.IsEnabled
    [pscustomobject]@{ Error = $err; Ok = $ok; Dialog = $d }
}
foreach ($case in @(@('', 'empty'), @('   ', 'blank'), @('a?.txt', 'invalid'), @('twin.txt ', 'trailing space'), @('CON.txt', 'reserved'), @('twin.txt', 'existing'), @('TWIN.TXT', 'existing, other case'))) {
    $r = Try-Rename 'keep.txt' $case[0]
    Check "rename to $($case[1]) is refused" ($r.Error -or -not $r.Ok) "error='$($r.Error)' ok=$($r.Ok)"
    Answer-Dialog 'Cancel' | Out-Null
}
$r = Try-Rename 'keep.txt' 'KEEP.txt'
Check 'case-only rename allowed' ($r.Ok -and -not $r.Error) "error='$($r.Error)'"
Answer-Dialog 'OK' | Out-Null; Start-Sleep 1
Check 'case-only rename applied' ((Get-ChildItem "$ops\Inbox" -Filter 'keep.txt').Name -ceq 'KEEP.txt') "inbox=$(Inbox) $(Show-Dialog)"
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- copy keeps the selection consistent ---
Select-Rows 'twin.txt'; Invoke-Button 'Copy selected files here' | Out-Null; Start-Sleep 1
$selected = @(Get-RowElements | Where-Object { $_.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Current.IsSelected })
Check 'after copy: screen selection and buttons agree' (($selected.Count -gt 0) -eq ((Buttons) -contains 'Delete=True')) "selected=$($selected.Count) $(Buttons)"

# --- undo when the original name is taken again / file changed outside ---
Select-Rows 'twin.txt'; Invoke-Button 'Move selected files here' | Out-Null; Start-Sleep 1
if (Get-Dialog) { Answer-Dialog 'Replace' | Out-Null; Start-Sleep 1 }
Set-Content "$ops\Inbox\twin.txt" 'a new file with the same name'
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
$msg = Show-Dialog
Check 'undo with the name taken: explained, nothing overwritten' ((Get-Content "$ops\Inbox\twin.txt") -eq 'a new file with the same name' -and $msg -match 'Keep the rest') $msg
Answer-Dialog 'Yes' | Out-Null
Remove-Item "$ops\Inbox\twin.txt" # the user fixes the problem…
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5 # …and tries again
Check 'retried undo finishes the job' ((Get-Content "$ops\Inbox\twin.txt" -ErrorAction SilentlyContinue) -eq 'inbox twin' -and (Test-Path "$ops\Sorted\twin.txt")) "$(Show-Dialog) inbox=$(Inbox) sorted=$(Sorted)"
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

# --- program-folder file: extra confirmation, "No" leaves it alone ---
Set-Settings -Folders 'C:\data' -Destinations "$ops\Sorted"
Start-App
Select-Rows 'soundtrack.wav'; Invoke-Button 'Move selected files here' | Out-Null
$msg = Show-Dialog; Answer-Dialog 'No' | Out-Null
Check 'program-folder file asks first' ($msg -match 'program folders') $msg
Check 'answering No keeps it' (Test-Path 'C:\data\Game\soundtrack.wav')

# --- destination folder deleted outside the app ---
Remove-Item "$ops\Sorted" -Recurse -Force
Invoke-Button 'Refresh' | Out-Null; Start-Sleep 1
Select-Rows 'readme.md'; Invoke-Button 'Move selected files here' | Out-Null
$msg = Show-Dialog; Answer-Dialog 'Yes' | Out-Null; Start-Sleep 1
Check 'missing destination: asks to create it, then moves' ($msg -match 'does not exist' -and (Test-Path "$ops\Sorted\readme.md")) $msg
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }

Check 'no crash at the end' (-not (Test-Crashed)) (Show-Dialog)
Save-Shot '06-operations'
