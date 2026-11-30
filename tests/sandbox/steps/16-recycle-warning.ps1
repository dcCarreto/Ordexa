# A file too big for the Recycle Bin: Windows' own "delete permanently?" warning must be visible (not hidden behind
# Ordexa while the app waits in "Working…"), and answering No must keep the file.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
$w = 'C:\nuke'
Remove-Item $w -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory $w | Out-Null
$chunk = New-Object byte[] (4MB); (New-Object Random 3).NextBytes($chunk)
$f = [IO.File]::Create("$w\too-big.bin"); foreach ($i in 1..10) { $f.Write($chunk, 0, $chunk.Length) }; $f.Dispose()   # 40 MB

# Recycle Bin of C: limited to 1 MB
$volume = (Get-CimInstance Win32_Volume -Filter "DriveLetter='C:'").DeviceID -replace '^\\\\\?\\Volume(\{[^}]+\})\\$', '$1'
$key = "HKCU:\Software\Microsoft\Windows\CurrentVersion\Explorer\BitBucket\Volume\$volume"
New-Item $key -Force | Out-Null
Set-ItemProperty $key MaxCapacity 1 -Type DWord
Set-ItemProperty $key NukeOnDelete 0 -Type DWord

Set-Settings -Folders $w
Start-App
Select-Rows 'too-big.bin'
Invoke-Button 'Delete' | Out-Null
Answer-Dialog 'Yes' | Out-Null   # Ordexa's own "Move to the Recycle Bin?"
$warning = Wait-Until { Get-Dialogs | Where-Object { (Get-Texts $_) -match 'too big|permanently|Recycle Bin' -and $_.Current.ClassName -ne 'Popup' } | Select-Object -First 1 } 15
Save-Shot '16-recycle-warning' | Out-Null
if ($warning) {
    "warning: [$($warning.Current.Name)] $(Get-Texts $warning)"
    $fg = Add-Type -Name Fg -Namespace W -MemberDefinition '[DllImport("user32.dll")] public static extern IntPtr GetForegroundWindow();' -PassThru
    $front = $fg::GetForegroundWindow()
    Check 'too-big warning is on screen' (-not $warning.Current.IsOffscreen) "rect $($warning.Current.BoundingRectangle)"
    Check 'too-big warning is the active window' ($front -eq [IntPtr]$warning.Current.NativeWindowHandle) "foreground=$front warning=$($warning.Current.NativeWindowHandle)"
    $no = Find-El 'No' $null $warning
    [Native]::SetForegroundWindow([IntPtr]$warning.Current.NativeWindowHandle) | Out-Null
    Click-El $no; Start-Sleep 2
    Check 'answering No keeps the file' (Test-Path "$w\too-big.bin") (Show-Dialog)
    if (Get-Dialog) { "after: $(Show-Dialog)"; Answer-Dialog 'OK' | Out-Null }
} else {
    Check 'too-big warning shown' $false (Show-Dialog)
}
Check 'no crash' (-not (Test-Crashed)) (Show-Dialog)
Remove-ItemProperty $key MaxCapacity
Stop-App
