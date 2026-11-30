# Language: asked once at the first start (or taken from the installer) and kept; English and Portuguese (Brazil).
$settings = "$DataDir\settings.json"
function Saved { if (Test-Path $settings) { (Get-Content $settings -Raw | ConvertFrom-Json).Language } }
function Portuguese { [bool](Find-El 'Atualizar' $CT::Button) }
function English { [bool](Find-El 'Refresh' $CT::Button) }

# --- 1. first start asks; the answer is used and kept ---
Reset-Data
Start-Process $Exe
$q = Wait-Until { Get-LanguageQuestion } 20
Check 'first start asks the language' ([bool]$q)
Check 'offers English and Português (Brasil)' ($q -and (Find-El 'English' $CT::Button $q) -and (Find-El 'Português (Brasil)' $CT::Button $q)) "$(Get-Texts $q)"
Check 'the main window waits for the answer' (-not (Get-MainWindow))
Save-Shot '20-language-question' | Out-Null
Skip-LanguageQuestion 'Português (Brasil)'
Check 'opens in Portuguese' ([bool](Wait-Until { Portuguese } 20))
Check 'the choice is saved' ((Saved) -eq 'pt-BR') "saved: $(Saved)"
Stop-App
Start-Process $Exe
Wait-Until { Get-MainWindow } 20 | Out-Null
Start-Sleep 2
Check 'next start: not asked again' (-not (Get-LanguageQuestion) -and (Get-MainWindow))
Check 'next start: still Portuguese' (Portuguese)
Stop-App

# --- 2. English ---
Reset-Data
Start-Process $Exe
Wait-Until { Get-LanguageQuestion } 20 | Out-Null
Skip-LanguageQuestion 'English'
Check 'English chosen: opens in English and saves it' ((Wait-Until { English } 20) -and (Saved) -eq 'en') "saved: $(Saved)"
Stop-App

# --- 3. closed without choosing: Windows' language this time, asked again next time ---
Reset-Data
Start-Process $Exe
$q = Wait-Until { Get-LanguageQuestion } 20
if ($q) { $q.GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close() }
Check 'closing the question still opens Ordexa (in the Windows language)' ([bool](Wait-Until { English } 20)) (Show-Dialog)
Check 'and saves no language' (-not (Saved))
Stop-App
Start-Process $Exe
Check 'so the next start asks again' ([bool](Wait-Until { Get-LanguageQuestion } 20))
Stop-App

# --- 4. language from the installer (--language=), only when none is saved yet ---
Reset-Data
Start-Process $Exe -ArgumentList '--language=pt-BR'
Wait-Until { Get-MainWindow } 20 | Out-Null
Start-Sleep 2
Check 'installer language: no question, Portuguese, saved' (-not (Get-LanguageQuestion) -and (Portuguese) -and (Saved) -eq 'pt-BR') "saved: $(Saved)"
Stop-App
Start-Process $Exe -ArgumentList '--language=en'
Wait-Until { Get-MainWindow } 20 | Out-Null
Start-Sleep 2
Check 'a saved choice wins over the installer''s (reinstall)' ((Portuguese) -and (Saved) -eq 'pt-BR') "saved: $(Saved)"
Stop-App
Reset-Data
Start-Process $Exe -ArgumentList '--language=xx'
Check 'unknown installer language: asks instead' ([bool](Wait-Until { Get-LanguageQuestion } 20))
Stop-App

# --- 5. started hidden at sign-in without a saved language: no question popping up ---
Reset-Data
Set-Settings -Language '' -Tray
Start-Process $Exe -ArgumentList '--tray'
Start-Sleep 6
Check 'started hidden: no language question' ((Get-App) -and -not (Get-LanguageQuestion))
Stop-App

# --- 6. the real installer: it always asks the language, then opens Ordexa in it ---
$setup = 'C:\Ordexa\dist\Ordexa-Setup-0.0.1.exe'
$userDir = "$env:LOCALAPPDATA\Programs\Ordexa"
Reset-Data
Remove-Item $userDir -Recurse -Force -ErrorAction SilentlyContinue   # leftovers make Setup ask "folder exists"
# Inno's own windows show no buttons to UI Automation: driven by keyboard, as a person could.
function Get-SetupWindow([string]$Class) {
    $ids = @(Get-Process 'Ordexa-Setup*' -ErrorAction SilentlyContinue | ForEach-Object Id)
    @($AE::RootElement.FindAll($Scope::Children, [System.Windows.Automation.Condition]::TrueCondition)) |
        Where-Object { $_.Current.ProcessId -in $ids -and (-not $Class -or $_.Current.ClassName -eq $Class) } | Select-Object -First 1
}
function Press([string]$Keys, $Window) {
    if ($Window) { [Native]::SetForegroundWindow([IntPtr]$Window.Current.NativeWindowHandle) | Out-Null; Start-Sleep 0.5 }
    [System.Windows.Forms.SendKeys]::SendWait($Keys); Start-Sleep 1.5
}
Start-Process $setup
Press '{ENTER}' (Wait-Until { Get-SetupWindow '#32770' } 30)          # install mode: for me only (the default)
$lang = Wait-Until { Get-SetupWindow 'TSelectLanguageForm' } 20
Check 'installer asks the language' ([bool]$lang)
Press 'P' $lang                                                        # Português (Brasil)
Save-Shot '20-installer-language' | Out-Null
"info: installer language page -> see shots\20-installer-language.png (expected: 'Select the language for Ordexa and its installation.', Português Brasileiro selected)"
Press '{ENTER}' $lang
$wizard = Wait-Until { Get-SetupWindow 'TWizardForm' } 20
Press '{ENTER}' $wizard                                                # folder
Press '{ENTER}' $wizard                                                # extra tasks
Press '{ENTER}' $wizard                                                # ready: install
Wait-Until { Test-Path "$userDir\unins000.exe" } 120 | Out-Null
Start-Sleep 4
Save-Shot '20-installer-finished' | Out-Null
Press '{ENTER}' (Get-SetupWindow 'TWizardForm')                       # finish, with "open Ordexa" ticked
$opened = Wait-Until { Get-MainWindow } 30
Check 'installer opens Ordexa at the end, with no language question' ([bool]$opened -and -not (Get-LanguageQuestion)) "app=$([bool](Get-App)) $(Show-Dialog)"
Check 'in the language picked in the installer, saved' ((Portuguese) -and (Saved) -eq 'pt-BR') "saved: $(Saved)"
Save-Shot '20-after-install' | Out-Null
Stop-App
Get-Process 'Ordexa-Setup*' -ErrorAction SilentlyContinue | Stop-Process -Force
$u = Get-ChildItem $userDir -Filter 'unins*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($u) { Start-Process $u.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait | Out-Null }
Wait-Until { -not (Get-Process '_iu*', '_unins*', 'unins*' -ErrorAction SilentlyContinue) } 60 | Out-Null
Reset-Data
