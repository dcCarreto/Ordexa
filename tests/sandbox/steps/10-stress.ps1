# Big lists, search input, keyboard focus traps, cancelling a long operation, closing the app mid-operation.
$s = 'C:\stress'
Stop-App
if (-not (Test-Path "$s\many\d50")) {   # creating 50,000 files is slow: keep them between runs
    Remove-Item $s -Recurse -Force -ErrorAction SilentlyContinue
    foreach ($d in 1..50) {
        $dir = New-Item -ItemType Directory "$s\many\d$d" -Force
        foreach ($f in 1..1000) { [IO.File]::WriteAllText("$($dir.FullName)\file $d-$f.txt", 'x') }
    }
}
Remove-Item "$s\copyme", "$s\dest", "$s\huge.bin" -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$s\copyme", "$s\dest" | Out-Null
$chunk = New-Object byte[] (4MB); (New-Object Random 1).NextBytes($chunk)
foreach ($f in 1..300) { [IO.File]::WriteAllBytes("$s\copyme\c$f.bin", $chunk) }   # 1.2 GB: long enough to cancel
$big = [IO.File]::Create("$s\huge.bin"); foreach ($i in 1..400) { $big.Write($chunk, 0, $chunk.Length) }; $big.Dispose()   # 1.6 GB of real data
Set-Content -LiteralPath "$s\special [1] (copy) 100% #a.txt" 'x'
$hugeHash = (Get-FileHash "$s\huge.bin" -Algorithm MD5).Hash
Set-Settings -Folders $s -Destinations "$s\dest"

$t = [Diagnostics.Stopwatch]::StartNew()
Start-App
$status = Wait-Until { (@((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Text))) | Where-Object { $_.Current.Name -match '^[\d,.]+ files' } | Select-Object -First 1).Current.Name } 60
"startup + scan of 51,502 files: $($t.ElapsedMilliseconds) ms, status='$status', memory $([int]((Get-App).WorkingSet64 / 1MB)) MB"
Check '50,302 files listed' (($status -replace '[,.]', '') -match '^50302 files') $status

# --- search box input (time = until the status bar shows the new count) ---
$searchBox = Find-El 'SearchBox' $CT::Edit
$statusEl = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Text))) | Where-Object { $_.Current.Name -match '^[\d,.]+ files' } | Select-Object -First 1
foreach ($q in '[1]', '(copy)', '100%', '#', '*', '\', '.*', 'FILE 7-99', ('x' * 500), '') {
    $before = $statusEl.Current.Name
    $t.Restart()
    $searchBox.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).SetValue($q)
    $after = Wait-Until { $n = $statusEl.Current.Name; if ($n -ne $before) { $n } } 5
    "search '$($q.Substring(0, [Math]::Min(12, $q.Length)))': $(if ($after) { $after } else { $before }) ($($t.ElapsedMilliseconds) ms)"
}
Set-Text 'SearchBox' '[1]' | Out-Null
Check 'search with brackets/percent/hash finds the file' ($statusEl.Current.Name -match '^1 files?') $statusEl.Current.Name
Check 'search: no crash' (-not (Test-Crashed)) (Show-Dialog)

# --- Del / Ctrl+Z typed in the search box must not touch files ---
Select-Rows 'special [1] (copy) 100% #a.txt'
$search = Find-El 'SearchBox' $CT::Edit
Click-El $search
[System.Windows.Forms.SendKeys]::SendWait('abc{BACKSPACE}{DEL}^z+{DEL}'); Start-Sleep 1
Check 'Del/Shift+Del/Ctrl+Z in the search box do not delete or undo' ((Test-Path -LiteralPath "$s\special [1] (copy) 100% #a.txt") -and -not (Get-Dialog)) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'No' | Out-Null }
Set-Text 'SearchBox' '' | Out-Null

# --- move 1,000 of the 50,000 files at once (Ctrl+A on a search, Ctrl+1), then undo: the list must keep up ---
Set-Text 'SearchBox' 'file 1-' | Out-Null
Wait-Until { $statusEl.Current.Name -match '^1[,.]?000 files' } 10 | Out-Null
Focus-Row 'file 1-1.txt'; Send-Keys '^a'
$t.Restart()
Send-Keys '^1'
$moved = Wait-Until { if ($statusEl.Current.Name -match '^0 files' -and @(Get-ChildItem "$s\dest" -File).Count -eq 1000) { $true } } 120
$moveMs = $t.ElapsedMilliseconds
"move 1,000 files out of 50,302: $moveMs ms"
Check 'bulk move: list updated' ([bool]$moved) "status=$($statusEl.Current.Name) dest=$(@(Get-ChildItem "$s\dest" -File).Count)"
$t.Restart()
Invoke-Button 'Undo' | Out-Null
$back = Wait-Until { if ($statusEl.Current.Name -match '^1[,.]?000 files' -and @(Get-ChildItem "$s\many\d1" -File).Count -eq 1000) { $true } } 120
"undo of 1,000 moves: $($t.ElapsedMilliseconds) ms"
Check 'bulk move undone, list back' ([bool]$back) "status=$($statusEl.Current.Name)"
Check 'bulk move + undo in under 20 s each' ($moveMs -lt 20000 -and $t.ElapsedMilliseconds -lt 20000)
Check 'bulk: no crash' (-not (Test-Crashed)) (Show-Dialog)
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Set-Text 'SearchBox' '' | Out-Null

# --- cancel a long copy halfway, then undo what was done ---
Set-Text 'SearchBox' '.bin' | Out-Null
$rows = Get-RowElements | Where-Object { $_.Current.Name -match '\\copyme\\' }
"selecting $($rows.Count) files"
$sel = $rows[0].GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern); $sel.Select()
foreach ($r in $rows[1..($rows.Count - 1)]) { $r.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).AddToSelection() }
Start-Sleep 1
(Find-El 'Copy selected files here' $CT::Button).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
# The sandbox copies 1.2 GB in about 2 s, too fast to click Cancel reliably: cancelling itself is covered by
# Cancel_stops_between_files_and_keeps_what_was_done_undoable (unit test). Here: the button is there while it runs.
$cancel = Wait-Until { $c = Find-El 'Cancel' $CT::Button; if ($c -and $c.Current.IsEnabled) { $c } } 3
"info: Cancel button seen during the operation: $([bool]$cancel) (timing-dependent; closing mid-copy below exercises the same cancel path)"
Wait-Until { @(Get-ChildItem "$s\dest" -File).Count -eq $rows.Count } 60 | Out-Null
Start-Sleep 1
Invoke-Button 'Undo' | Out-Null
Wait-Until { @(Get-ChildItem "$s\dest" -File).Count -eq 0 } 60 | Out-Null
Check 'undo removes every copy' (@(Get-ChildItem "$s\dest" -File).Count -eq 0 -and @(Get-ChildItem "$s\copyme").Count -eq 300) "dest=$(@(Get-ChildItem "$s\dest" -File).Count) source=$(@(Get-ChildItem "$s\copyme").Count) $(Show-Dialog)"
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Set-Text 'SearchBox' '' | Out-Null

# --- close the window during a long copy ---
Set-Text 'SearchBox' 'huge' | Out-Null   # (selecting among 50,000 rows through UI Automation is slow)
Select-Rows 'huge.bin'
(Find-El 'Copy selected files here' $CT::Button).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
# one 1.6 GB file: the bar must move inside it, not jump from 0 to 1 at the end
$seen = Wait-Until {
    foreach ($bar in @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::ProgressBar)))) {
        $range = $null
        if ($bar.TryGetCurrentPattern([System.Windows.Automation.RangeValuePattern]::Pattern, [ref]$range)) {
            $v = $range.Current.Value
            if ($v -gt 0.01 -and $v -lt 0.99) { return $v }
        }
    }
} 5
Check 'progress moves inside one big file' ([bool]$seen) "value seen: $seen"
$w = Get-MainWindow
$w.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
Start-Sleep 1
$msg = Show-Dialog
Check 'closing during a copy asks first' ($msg -match 'still being processed') "app alive=$([bool](Get-App)) $msg"
if (Get-Dialog) { Answer-Dialog 'Yes' | Out-Null }
Wait-Until { -not (Get-App) } 120 | Out-Null
Check 'app closes right away (stops inside the file)' (-not (Get-App))
$left = Get-Item "$s\dest\huge.bin" -ErrorAction SilentlyContinue
$history = Get-Content "$DataDir\history.json" -Raw
# Either the copy was stopped (no file at all) or it had already finished (complete and in the history): never half a file.
Check 'no half-written file left' (-not $left -or (Get-FileHash $left.FullName -Algorithm MD5).Hash -eq $hugeHash) "dest huge.bin = $(if ($left) { $left.Length } else { 'none' })"
Check 'the history matches the disk' ([bool]$left -eq ($history -match 'huge\.bin')) "file=$([bool]$left) in history=$($history -match 'huge\.bin')"
