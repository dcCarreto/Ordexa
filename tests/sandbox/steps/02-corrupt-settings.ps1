# The app must start (and say what it could not load) whatever is in settings.json / history.json.
function Try-Start([string]$Label, [string]$Settings, [string]$History, [switch]$LockSettings) {
    Reset-Data
    New-Item -ItemType Directory -Force $DataDir | Out-Null
    if ($null -ne $Settings) { Set-Content "$DataDir\settings.json" $Settings -Encoding UTF8 }
    if ($null -ne $History) { Set-Content "$DataDir\history.json" $History -Encoding UTF8 }
    $lock = if ($LockSettings) { [IO.File]::Open("$DataDir\settings.json", 'Open', 'ReadWrite', 'None') }
    Start-Process $Exe | Out-Null
    Start-Sleep -Seconds 4
    Skip-LanguageQuestion   # defaults (no language saved) ask it first
    Start-Sleep -Seconds 1
    $alive = [bool](Get-App)
    $window = [bool](Get-MainWindow)
    $dialog = Show-Dialog
    Check $Label ($alive -and $window -and -not (Test-Crashed)) "alive=$alive window=$window $dialog"
    if (-not ($alive -and $window)) { Save-Shot "02-$($Label -replace '\W','_')" | Out-Null }
    if ($lock) { $lock.Dispose() }
    Stop-App
}

Try-Start 'invalid json' '{ not json' $null
Check 'invalid json kept as .bak' (Test-Path "$DataDir\settings.json.bak")
Try-Start 'json null' 'null' $null
Try-Start 'lists are null' '{"ScanFolders": null, "Destinations": null}' $null
Try-Start 'null entries in lists' '{"ScanFolders": [null, ""], "Destinations": [null, ""]}' $null
Try-Start 'wrong types' '{"ScanFolders": 5, "Destinations": {"a": 1}}' $null
Try-Start 'missing and weird folders' '{"ScanFolders": ["C:\\nope", "Z:\\gone", "relative\\path", "C:\\Windows", "\\\\server\\share"], "Destinations": ["C:\\nope\\dest", "Q:\\x", "relative"]}' $null
Try-Start 'invalid path characters' '{"ScanFolders": ["C:\\a|b<c>"], "Destinations": ["C:\\a|b"]}' $null
Try-Start 'empty file' '' $null
Try-Start 'binary garbage' ([string][char]0 * 50) $null
Try-Start 'locked settings file' '{"ScanFolders": [], "Destinations": []}' $null -LockSettings
Try-Start 'history invalid json' $null '[{ broken'
Try-Start 'history null entries' $null '[null, {"Description": null, "Timestamp": "2026-01-01T00:00:00", "Operations": null}]'
Try-Start 'history ops with nulls' $null '[{"Description": "x", "Timestamp": "2026-01-01T00:00:00", "Operations": [null, {"Kind": 0, "Source": null, "Target": null}, {"Kind": 99, "Source": "C:\\a", "Target": "C:\\b"}]}]'
Try-Start 'history is an object' $null '{"a": 1}'
