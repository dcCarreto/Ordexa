# Live updates from outside changes, and managing the scanned folders through the real folder picker.
$live = 'C:\live'
Remove-Item $live -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$live\sub" | Out-Null
Set-Content "$live\first.txt" 'x'; Set-Content "$live\sub\inner.txt" 'x'
Reset-Data
Start-App   # no folders yet: welcome screen

# Picks a folder in the Windows folder dialog that "Add folder" opens.
function Pick-Folder([string]$Path) {
    Invoke-Button 'Add folder' | Out-Null
    Complete-FileDialog $Path
}
function Folders { (Get-Content "$DataDir\settings.json" -Raw -ErrorAction SilentlyContinue | ConvertFrom-Json).ScanFolders -join ',' }

Pick-Folder 'C:\Windows'
$msg = Show-Dialog
Check 'protected folder refused with an explanation' ($msg -match 'system or program location') $msg
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Pick-Folder 'C:\'
$msg = Show-Dialog
Check 'drive root refused' ($msg -match 'system or program location') $msg
if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
Pick-Folder $live
Check 'folder added' ((Folders) -eq $live) (Folders)
Pick-Folder $live
Check 'same folder twice: not duplicated' ((Folders) -eq $live) (Folders)
Pick-Folder "$live\sub"
$rows = @(Get-Rows)
Check 'subfolder of a folder: files not listed twice' (($rows | Where-Object { $_ -like '*inner.txt' }).Count -eq 1) "rows=$($rows -join ',') folders=$(Folders)"

# --- outside changes ---
Set-Content "$live\created.txt" 'x'
Check 'created outside -> appears' ([bool](Wait-Until { Get-Rows | Where-Object { $_ -like '*created.txt' } } 5))
Rename-Item "$live\created.txt" 'renamed.txt'
Check 'renamed outside -> updated' ([bool](Wait-Until { (Get-Rows | Where-Object { $_ -like '*renamed.txt' }) -and -not (Get-Rows | Where-Object { $_ -like '*created.txt' }) } 5))
Remove-Item "$live\renamed.txt"
Check 'deleted outside -> removed' ([bool](Wait-Until { -not (Get-Rows | Where-Object { $_ -like '*renamed.txt' }) } 5))
New-Item -ItemType Directory "$live\newdir" | Out-Null; Set-Content "$live\newdir\in-new-dir.txt" 'x'
Check 'new folder with files -> appear' ([bool](Wait-Until { Get-Rows | Where-Object { $_ -like '*in-new-dir.txt' } } 8))
Set-Content "$live\newdir\photo.png" 'x'; Set-Content "$live\newdir\tool.exe" 'MZ'
Start-Sleep 1
Set-Content "$live\newdir\engine.dll" 'MZ'   # newdir becomes a program folder
Start-Sleep 3
$rows = @(Get-Rows)
"after a .dll appears: $(($rows | Where-Object { $_ -like '*newdir*' } | Split-Path -Leaf) -join ',')"
Check 'a folder that becomes a program folder hides its program parts' (-not ($rows | Where-Object { $_ -like '*tool.exe' })) 'tool.exe should disappear'

# --- thousands of changes at once (watcher buffer overflow -> full rescan) ---
New-Item -ItemType Directory "$live\bulk" | Out-Null
1..5000 | ForEach-Object { [IO.File]::WriteAllText("$live\bulk\file$_.txt", 'x') }
$last = 0
$count = Wait-Until { $script:last = @(Get-Rows | Where-Object { $_ -like '*\bulk\*' }).Count; if ($script:last -eq 5000) { $script:last } } 30
Check '5000 files created at once -> all listed' ($count -eq 5000) "listed=$last"
Start-Sleep 4
$status = (@((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Text))) | Where-Object { $_.Current.Name -match '^[\d,.]+ files' } | Select-Object -First 1).Current.Name -replace '[,.]', ''
$expected = @(Get-ChildItem $live -Recurse -File | Where-Object { $_.Name -notin 'tool.exe', 'engine.dll' }).Count # listable files on disk
Check '...and the count stays right (status bar)' ($status -match "^$expected files") "status='$status' expected=$expected"
Remove-Item "$live\bulk" -Recurse -Force
Check 'bulk folder deleted -> all removed' ([bool](Wait-Until { -not (Get-Rows | Where-Object { $_ -like '*\bulk\*' }) } 30))

# --- the scanned folder itself is deleted / renamed outside ---
Rename-Item $live 'live-renamed'
Start-Sleep 4
Check 'scanned folder renamed outside: no crash' (-not (Test-Crashed)) (Show-Dialog)
Invoke-Button 'Refresh' | Out-Null; Start-Sleep 2
Check 'after refresh nothing from the old path' (-not (Get-Rows)) "rows=$(@(Get-Rows).Count)"
Rename-Item 'C:\live-renamed' 'live'
Invoke-Button 'Refresh' | Out-Null; Start-Sleep 2
Check 'folder back + refresh: listed again' (@(Get-Rows).Count -gt 0)
Remove-Item $live -Recurse -Force
Start-Sleep 4
Check 'scanned folder deleted outside: no crash' (-not (Test-Crashed)) (Show-Dialog)

# --- remove folder from the list ---
$remove = @((Get-MainWindow).FindAll($Scope::Descendants, (Prop $AE::ControlTypeProperty $CT::Button)) | Where-Object { $_.Current.HelpText -eq 'Stop organizing this folder' })
$remove | ForEach-Object { $_.GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1 }
Check 'all folders removed -> welcome screen again' ([bool](Find-El 'Welcome to Ordexa' $CT::Text)) (Folders)
Save-Shot '09-live'
