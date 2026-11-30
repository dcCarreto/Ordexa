# Settings window: language, start with Windows, keep running when closed, update checks, data folder. Cancel changes nothing.
$runKey = 'HKCU:\Software\Microsoft\Windows\CurrentVersion\Run'
function RunEntry { (Get-ItemProperty $runKey -ErrorAction SilentlyContinue).Ordexa }
function Saved { Get-Content "$DataDir\settings.json" -Raw | ConvertFrom-Json }
function Open-Settings([string]$Button = 'Settings') { Invoke-Button $Button | Out-Null; Wait-Until { Get-Dialog } 10 }
function Toggled([string]$Name, $In) { (Find-El $Name $CT::CheckBox $In).GetCurrentPattern([System.Windows.Automation.TogglePattern]::Pattern).Current.ToggleState -eq 'On' }
function Language($In) { @((Find-El 'LanguageBox' $CT::ComboBox $In).GetCurrentPattern([System.Windows.Automation.SelectionPattern]::Pattern).Current.GetSelection())[0].Current.Name }
function Pick-Language([string]$Name, $In) {
    $box = Find-El 'LanguageBox' $CT::ComboBox $In
    $box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Expand(); Start-Sleep 0.5
    $item = Wait-Until { $box.FindFirst($Scope::Descendants, (Prop $AE::NameProperty $Name)) } 5
    $item.GetCurrentPattern([System.Windows.Automation.SelectionItemPattern]::Pattern).Select(); Start-Sleep 0.3
    $box.GetCurrentPattern([System.Windows.Automation.ExpandCollapsePattern]::Pattern).Collapse(); Start-Sleep 0.3
}

Reset-Data
Remove-ItemProperty $runKey Ordexa -ErrorAction SilentlyContinue
Set-Settings -Folders 'C:\data\Good'      # English, closing the window quits
Start-App

# --- 1. opens with the current values ---
$d = Open-Settings
Check 'gear button opens Settings' ([bool]$d) (Show-Dialog)
Save-Shot '21-settings' | Out-Null
Check 'shows the current values' ((Language $d) -eq 'English' -and -not (Toggled 'StartWithWindowsBox' $d) -and -not (Toggled 'KeepRunningBox' $d) -and (Toggled 'UpdatesBox' $d)) "language=$(Language $d)"
Check 'says what the update check sends' ((Get-Texts $d) -match 'Nothing about you or your files is sent') (Get-Texts $d)

# --- 2. Cancel changes nothing ---
Set-Check 'StartWithWindowsBox' $true $d | Out-Null
Pick-Language 'Português (Brasil)' $d
Answer-Dialog 'Cancel' | Out-Null
Check 'Cancel: nothing saved' (-not (RunEntry) -and (Saved).Language -eq 'en') "run=$(RunEntry) language=$((Saved).Language)"

# --- 3. Save applies everything ---
$d = Open-Settings
Set-Check 'StartWithWindowsBox' $true $d | Out-Null
Set-Check 'KeepRunningBox' $true $d | Out-Null
Set-Check 'UpdatesBox' $false $d | Out-Null
Pick-Language 'Português (Brasil)' $d
Answer-Dialog 'Save' | Out-Null
$note = Show-Dialog
Check 'new language: says it is used next time' ($note -match 'next time Ordexa opens') $note
Answer-Dialog 'OK' | Out-Null
$s = Saved
Check 'Save: start with Windows' ((RunEntry) -match 'Ordexa\.exe" --tray') "$(RunEntry)"
Check 'Save: keep running, no update checks, Portuguese' ($s.CloseToTray -eq $true -and $s.CheckForUpdates -eq $false -and $s.Language -eq 'pt-BR') ($s | ConvertTo-Json -Compress)
Check 'the window stays in English until Ordexa opens again' ([bool](Find-El 'Refresh' $CT::Button))
(Get-MainWindow).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep 2
Check 'keep running applies right away: closing hides' ((Get-App) -and -not (Get-MainWindow))

# --- 4. next start: Portuguese, and Settings shows what was saved ---
Start-App
Check 'next start in Portuguese' ([bool](Find-El 'Atualizar' $CT::Button))
$d = Open-Settings 'Configurações'
Check 'Settings in Portuguese shows the saved values' ((Language $d) -eq 'Português (Brasil)' -and (Toggled 'StartWithWindowsBox' $d) -and (Toggled 'KeepRunningBox' $d) -and -not (Toggled 'UpdatesBox' $d)) "language=$(Language $d)"
Answer-Dialog 'Cancelar' | Out-Null

# --- 5. update checks off: Ordexa asks nothing; turned on: it asks soon (a stand-in server counts the requests) ---
$log = 'C:\work\settings-requests.log'
Remove-Item $log -ErrorAction SilentlyContinue
$server = Start-Job -ArgumentList $log {
    param($log)
    $l = [System.Net.HttpListener]::new(); $l.Prefixes.Add('http://localhost:8770/'); $l.Start()
    while ($true) { $c = $l.GetContext(); Add-Content $log $c.Request.Url.AbsolutePath; $c.Response.StatusCode = 404; $c.Response.Close() }
}
$env:ORDEXA_UPDATE_URL = 'http://localhost:8770/latest'
Start-App
Start-Sleep 40
Check 'update checks off: GitHub is not asked' (-not (Test-Path $log)) "$(Get-Content $log -ErrorAction SilentlyContinue)"
$d = Open-Settings 'Configurações'
Set-Check 'UpdatesBox' $true $d | Out-Null
Answer-Dialog 'Salvar' | Out-Null
Check 'turned on: asks within a minute' ([bool](Wait-Until { Test-Path $log } 45))
Check 'no crash' (-not (Test-Crashed)) (Show-Dialog)
Stop-App
Stop-Job $server; Remove-Job $server -Force
Remove-Item Env:\ORDEXA_UPDATE_URL

# --- 6. the data folder opens in File Explorer ---
Set-Settings -Folders 'C:\data\Good'
Start-App
$d = Open-Settings
Invoke-Button 'DataFolderButton' $d | Out-Null
$explorer = Wait-Until { @($AE::RootElement.FindAll($Scope::Children, (Prop $AE::ClassNameProperty 'CabinetWClass'))) | Where-Object { $_.Current.Name -match 'Ordexa' } | Select-Object -First 1 } 10
Check 'Open folder shows the data folder' ([bool]$explorer) "$(@($AE::RootElement.FindAll($Scope::Children, (Prop $AE::ClassNameProperty 'CabinetWClass'))) | ForEach-Object { $_.Current.Name })"
if ($explorer) { $explorer.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
Answer-Dialog 'Cancel' | Out-Null

Stop-App
Remove-ItemProperty $runKey Ordexa -ErrorAction SilentlyContinue
Reset-Data
