# Installer: admin and per-user installs, upgrade and uninstall while the app runs, keeping or removing settings.
$setup = 'C:\Ordexa\dist\Ordexa-Setup-0.0.1.exe'
$machineDir = "$env:ProgramFiles\Ordexa"
$userDir = "$env:LOCALAPPDATA\Programs\Ordexa"
$machineLnk = "$env:ProgramData\Microsoft\Windows\Start Menu\Programs\Ordexa.lnk"
$uninstallKey = 'HKLM:\SOFTWARE\Microsoft\Windows\CurrentVersion\Uninstall\{6F2A9C1E-3B7D-4E8A-9C55-0D1E2F3A4B5C}_is1'
Reset-Data
Remove-Item $machineDir, $userDir -Recurse -Force -ErrorAction SilentlyContinue   # leftovers of earlier runs

function Run-Setup([string[]]$Arguments) {
    $p = Start-Process $setup -ArgumentList $Arguments -Wait -PassThru
    $p.ExitCode
}
function Run-Uninstall([string]$Dir, [string[]]$Arguments) {
    $u = Get-ChildItem $Dir -Filter 'unins*.exe' | Select-Object -First 1
    if (-not $u) { return 'no uninstaller' }
    # the uninstaller copies itself to %TEMP% and exits; wait for the copy too
    Start-Process $u.FullName -ArgumentList $Arguments -Wait | Out-Null
    Wait-Until { -not (Get-Process '_iu*', '_unins*', 'unins*' -ErrorAction SilentlyContinue) } 60 | Out-Null
}

# --- 1. silent install for all users (admin) ---
$code = Run-Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLUSERS', '/LOG=C:\work\setup1.log'
Check 'admin install exit 0' ($code -eq 0) "exit=$code"
Check 'installed in Program Files' (Test-Path "$machineDir\Ordexa.exe")
Check 'Start Menu shortcut for all users' (Test-Path $machineLnk)
Check 'listed in Apps & features' (Test-Path $uninstallKey) "$((Get-ItemProperty $uninstallKey -ErrorAction SilentlyContinue).DisplayName)"
Check 'no stray language resource folders' (-not (Test-Path "$machineDir\de")) "$(@(Get-ChildItem $machineDir -Directory).Name -join ',')"

# --- 2. the installed app runs ---
New-Item -ItemType Directory -Force C:\inst | Out-Null; Set-Content C:\inst\doc.txt 'x'
Set-Settings -Folders 'C:\inst'
Start-App "$machineDir\Ordexa.exe"
Check 'installed app opens and lists files' ((Get-Rows) -contains 'C:\inst\doc.txt')

# --- 3. reinstall (upgrade): refused while the app is open (AppMutex), done once it is closed ---
$code = Run-Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLUSERS', '/LOG=C:\work\setup2.log'
Check 'upgrade waits while the app runs (nothing replaced under it)' ($code -ne 0 -and (Get-App) -and (Test-Path "$machineDir\Ordexa.exe")) "exit=$code; app running=$([bool](Get-App)); $((Get-Content C:\work\setup2.log -ErrorAction SilentlyContinue | Select-String 'running|mutex' | Select-Object -First 2) -join ' / ')"
Stop-App
$code = Run-Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/ALLUSERS', '/LOG=C:\work\setup2b.log'
Check 'upgrade after closing the app finishes' ($code -eq 0) "exit=$code"
Check 'still installed after upgrade' (Test-Path "$machineDir\Ordexa.exe")
Check 'third-party notices installed' (Test-Path "$machineDir\notices\THIRD-PARTY-NOTICES.txt")
Check 'settings kept after upgrade' ((Get-Content "$DataDir\settings.json" -Raw) -match 'inst')

# --- 4. uninstall while the app is open: refused (nothing half-removed); after closing it, silent uninstall keeps settings ---
if (-not (Get-App)) { Start-App "$machineDir\Ordexa.exe" }
Run-Uninstall $machineDir '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\work\uninst1.log'
Start-Sleep 2
Check 'uninstall refused while the app runs' ((Test-Path "$machineDir\Ordexa.exe") -and (Test-Path $uninstallKey) -and (Get-App)) "app running=$([bool](Get-App)); $((Get-Content C:\work\uninst1.log -ErrorAction SilentlyContinue | Select-Object -Last 3) -join ' / ')"
Check 'app still works after the refused uninstall' (-not (Test-Crashed))
Stop-App
Run-Uninstall $machineDir '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\work\uninst2.log'
Start-Sleep 2
Check 'uninstalled after closing the app' (-not (Test-Path $machineDir)) "left: $(@(Get-ChildItem $machineDir -Recurse -ErrorAction SilentlyContinue).Count) items"
Check 'shortcut removed' (-not (Test-Path $machineLnk))
Check 'removed from Apps & features' (-not (Test-Path $uninstallKey))
Check 'settings kept (silent uninstall answers No)' (Test-Path "$DataDir\settings.json")

# --- 5. default install is per user (no admin, no flag), then uninstall answering Yes to remove settings ---
$code = Run-Setup '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\work\setup3.log'
Check 'per-user install exit 0' ($code -eq 0) "exit=$code"
Check 'installed in the user profile' (Test-Path "$userDir\Ordexa.exe")
Check 'not in Program Files' (-not (Test-Path "$machineDir\Ordexa.exe"))
$u = Get-ChildItem $userDir -Filter 'unins*.exe' | Select-Object -First 1
Start-Process $u.FullName -ArgumentList '/SILENT', '/NORESTART' | Out-Null
$box = Wait-Until {
    $pids = @(Get-Process '_iu*', '_unins*', 'unins*' -ErrorAction SilentlyContinue | ForEach-Object Id)
    @($AE::RootElement.FindAll($Scope::Children, (Prop $AE::ClassNameProperty '#32770'))) |
        Where-Object { $_.Current.ProcessId -in $pids -and (Get-Texts $_) -match 'remove your Ordexa settings' } | Select-Object -First 1
} 60
Check 'uninstall asks about settings' ([bool]$box) $(if ($box) { Get-Texts $box })
if ($box) {
    $yes = Find-El 'Yes' $null $box
    [Native]::SetForegroundWindow([IntPtr]$box.Current.NativeWindowHandle) | Out-Null
    Click-El $yes
}
Wait-Until { -not (Get-Process '_iu*', '_unins*', 'unins*' -ErrorAction SilentlyContinue) } 60 | Out-Null
Start-Sleep 2
Check 'per-user uninstall removes the app' (-not (Test-Path "$userDir\Ordexa.exe"))
Check 'answering Yes removes the settings' (-not (Test-Path $DataDir)) "$(Get-ChildItem $DataDir -ErrorAction SilentlyContinue | ForEach-Object Name)"
