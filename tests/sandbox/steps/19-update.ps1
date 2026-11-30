# Automatic updates. A stand-in for GitHub on this PC (ORDEXA_UPDATE_URL) offers "9.9.9", which is the current installer:
# Ordexa downloads and checks it, asks, and on Yes closes, updates itself and opens again. Bad downloads are never offered.
$setup = 'C:\Ordexa\dist\Ordexa-Setup-0.0.1.exe'
$userDir = "$env:LOCALAPPDATA\Programs\Ordexa"
$installed = "$userDir\Ordexa.exe"
$updates = "$DataDir\Updates"
$srv = 'C:\work\upd'
Reset-Data
Remove-Item $srv -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force $srv, C:\upd-data | Out-Null
Set-Content C:\upd-data\a.txt 'x'
Copy-Item $setup "$srv\Ordexa-Setup-9.9.9.exe"
$sha = (Get-FileHash $setup -Algorithm SHA256).Hash.ToLower()

function Write-Release([string]$Version, [string]$Digest) {
    $json = @{ tag_name = "v$Version"; draft = $false; prerelease = $false
        assets = @(@{ name = "Ordexa-Setup-$Version.exe"; digest = "sha256:$Digest"; browser_download_url = 'http://localhost:8765/Ordexa-Setup-9.9.9.exe' }) } |
        ConvertTo-Json -Depth 4
    [IO.File]::WriteAllText("$srv\latest.json", $json)
}
function Find-UpdateQuestion { Get-Dialogs | Where-Object { (Get-Texts $_) -match 'new version of Ordexa' } | Select-Object -First 1 }
function Downloads { @(Get-Content "$srv\requests.log" -ErrorAction SilentlyContinue | Where-Object { $_ -like '*.exe' }).Count }

$server = Start-Job -ArgumentList $srv {
    param($root)
    $l = [System.Net.HttpListener]::new(); $l.Prefixes.Add('http://localhost:8765/'); $l.Start()
    while ($true) {
        $c = $l.GetContext()
        $name = $c.Request.Url.AbsolutePath.TrimStart('/')
        Add-Content "$root\requests.log" $name
        $file = if ($name -eq 'latest') { "$root\latest.json" } else { Join-Path $root $name }
        if (Test-Path $file -PathType Leaf) {
            $bytes = [IO.File]::ReadAllBytes($file); $c.Response.ContentLength64 = $bytes.Length; $c.Response.OutputStream.Write($bytes, 0, $bytes.Length)
        } else { $c.Response.StatusCode = 404 }
        $c.Response.Close()
    }
}
Write-Release '9.9.9' $sha
$up = Wait-Until { try { (Invoke-WebRequest 'http://localhost:8765/latest' -UseBasicParsing -TimeoutSec 2).StatusCode -eq 200 } catch { $false } } 20
Check 'stand-in release server runs' ([bool]$up) "$(Receive-Job $server 2>&1)"
Remove-Item "$srv\requests.log" -ErrorAction SilentlyContinue

$p = Start-Process $setup -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART', '/LOG=C:\work\upd-install.log' -Wait -PassThru
Check 'installed (per user) for the update test' ($p.ExitCode -eq 0 -and (Test-Path $installed)) "exit=$($p.ExitCode)"
$env:ORDEXA_UPDATE_URL = 'http://localhost:8765/latest'   # inherited by Ordexa, its installer and the reopened Ordexa
Set-Settings -Folders 'C:\upd-data'

# --- 1. found, downloaded, checked, asked; "No" changes nothing ---
Start-App $installed
$ask = Wait-Until { Find-UpdateQuestion } 90
Check 'asks to install the new version' ([bool]$ask) (Show-Dialog)
Check 'says both versions' ((Get-Texts $ask) -match '9\.9\.9.*you have 1\.0\.0') (Get-Texts $ask)
Check 'downloaded before asking' (Test-Path "$updates\Ordexa-Setup-9.9.9.exe") "$(Get-ChildItem $updates -ErrorAction SilentlyContinue | ForEach-Object Name)"
Answer-Dialog 'No' | Out-Null
Start-Sleep 3
Check '"No": Ordexa stays open, nothing installed' ((Get-App) -and -not (Get-Process 'Ordexa-Setup*' -ErrorAction SilentlyContinue))
Check 'not asked again right away' (-not (Find-UpdateQuestion))

# --- 2. next start asks again (no second download); "Yes" closes, updates and reopens ---
Stop-App
(Get-Item $installed).LastWriteTime = [datetime]'2000-01-01'   # the installer puts the real date back
$before = Downloads
Start-App $installed
$oldPid = (Get-App).Id
$ask = Wait-Until { Find-UpdateQuestion } 90
Check 'asks again at the next start' ([bool]$ask) (Show-Dialog)
Check 'without downloading it again' ((Downloads) -eq $before) "downloads: $before -> $(Downloads)"
Answer-Dialog 'Yes' | Out-Null
Check '"Yes" closes Ordexa for the installer' ([bool](Wait-Until { -not (Get-Process -Id $oldPid -ErrorAction SilentlyContinue) } 20))
$new = Wait-Until { Get-Process Ordexa -ErrorAction SilentlyContinue | Where-Object { $_.Id -ne $oldPid } | Select-Object -First 1 } 120
Check 'Ordexa opens again after the update' ([bool]$new) "setup running=$([bool](Get-Process 'Ordexa-Setup*' -ErrorAction SilentlyContinue))"
Check 'the installer replaced the app' ((Get-Item $installed).LastWriteTime.Year -gt 2000) "$((Get-Item $installed).LastWriteTime)"
Check 'reopened from the installed copy' ($new -and $new.Path -eq $installed) "$($new.Path)"
Check 'with its window' ([bool](Wait-Until { Get-MainWindow } 20))
Check 'the installer has finished' ([bool](Wait-Until { -not (Get-Process 'Ordexa-Setup*' -ErrorAction SilentlyContinue) } 60))
Check 'settings kept' ((Get-Content "$DataDir\settings.json" -Raw) -match 'upd-data')
Check 'no crash after the update' (-not (Test-Crashed)) (Show-Dialog)
Save-Shot '19-after-update' | Out-Null

# --- 3. hidden in the notification area: a notice, and the question once the window is opened ---
Stop-App
Set-Settings -Folders 'C:\upd-data' -Tray
# Windows delivers a new program's notices only after one shown while it was in use: open and close it once, as people do
# after installing (the installer opens Ordexa). That first notice is "Ordexa keeps running here…".
$env:ORDEXA_UPDATE_URL = ''
Start-App $installed
Click-El (Get-MainWindow)
(Get-MainWindow).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close(); Start-Sleep 10
Stop-App
$env:ORDEXA_UPDATE_URL = 'http://localhost:8765/latest'
Start-Process $installed -ArgumentList '--tray'
Start-Sleep 40
# Windows notifications are not visible to UI Automation (and the sandbox shows no banner): photograph the notification centre.
Start-Process 'ms-actioncenter:'; Start-Sleep 3
Save-Shot '19-update-notice' | Out-Null
[System.Windows.Forms.SendKeys]::SendWait('{ESC}'); Start-Sleep 1
"info: update notice -> see shots\19-update-notice.png (expected: 'Ordexa 9.9.9 is ready. Click to install it.')"
Check 'hidden: nothing asked while no window is shown' ((Get-App) -and -not (Find-UpdateQuestion))
Start-Process $installed
$ask = Wait-Until { Find-UpdateQuestion } 20
Check 'opening the window asks then' ([bool]$ask) (Show-Dialog)
Answer-Dialog 'No' | Out-Null

# --- 4. a download that does not match its SHA-256 is never offered, and is thrown away ---
Stop-App
Set-Settings -Folders 'C:\upd-data'
Write-Release '9.9.8' ('0' * 64)
Start-App $installed
Start-Sleep 45
Check 'tampered download: nothing offered' (-not (Find-UpdateQuestion)) (Show-Dialog)
Check 'tampered download: removed (and the older one too)' (@(Get-ChildItem $updates -File -ErrorAction SilentlyContinue).Count -eq 0) "$(Get-ChildItem $updates -ErrorAction SilentlyContinue | ForEach-Object Name)"

# --- 5. same version, and offline: nothing happens ---
Stop-App
Write-Release '0.0.1' $sha
Start-App $installed
Start-Sleep 40
Check 'same version: nothing offered' (-not (Find-UpdateQuestion))
Stop-App
Stop-Job $server; Remove-Job $server -Force
Start-App $installed
Start-Sleep 40
Check 'offline: nothing offered, no crash' (-not (Find-UpdateQuestion) -and -not (Test-Crashed)) (Show-Dialog)
Check 'offline: no error logged' (-not (Test-Path "$DataDir\log.txt")) "$(Get-Content "$DataDir\log.txt" -ErrorAction SilentlyContinue | Select-Object -First 3)"

# --- clean up ---
Stop-App
Remove-Item Env:\ORDEXA_UPDATE_URL
$u = Get-ChildItem $userDir -Filter 'unins*.exe' -ErrorAction SilentlyContinue | Select-Object -First 1
if ($u) { Start-Process $u.FullName -ArgumentList '/VERYSILENT', '/SUPPRESSMSGBOXES', '/NORESTART' -Wait | Out-Null }
Wait-Until { -not (Get-Process '_iu*', '_unins*', 'unins*' -ErrorAction SilentlyContinue) } 60 | Out-Null
Remove-Item $srv, C:\upd-data -Recurse -Force -ErrorAction SilentlyContinue
Reset-Data
