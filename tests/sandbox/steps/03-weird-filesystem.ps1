# Odd but legal file system content inside a scanned folder: the scan must finish, list what it should and not crash.
$w = 'C:\weird'
Remove-Item "\\?\$w" -Recurse -Force -ErrorAction SilentlyContinue
cmd /c "rmdir /s /q $w" 2>$null
New-Item -ItemType Directory $w | Out-Null

# Long path (> 260 chars)
$long = "\\?\$w\" + (('very long folder name ' * 3).Trim() + '\') * 5
[IO.Directory]::CreateDirectory($long) | Out-Null
[IO.File]::WriteAllText($long + 'deep report.txt', 'long path')
# Names Win32 normally refuses: trailing dot / trailing space (only creatable through \\?\)
[IO.File]::WriteAllText("\\?\$w\trailing dot.txt.", 'x')
[IO.File]::WriteAllText("\\?\$w\trailing space.txt ", 'x')
# Unicode / emoji / special characters
Set-Content -LiteralPath "$w\café ☕ 日本語.txt" 'unicode'
Set-Content -LiteralPath "$w\emoji 😀.txt" 'emoji'
Set-Content -LiteralPath "$w\song #1 & 100%.txt" 'special'
Set-Content -LiteralPath "$w\[brackets] {braces}.txt" 'special'
Set-Content -LiteralPath "$w\no extension" 'x'
Set-Content -LiteralPath "$w\.dotfile" 'x'
Copy-Item 'C:\data\Good\song.mp3' "$w\song #1.mp3"
Copy-Item 'C:\data\Good\clip.mp4' "$w\clip 100%.mp4"
# Attributes
Set-Content "$w\hidden.txt" 'x'; (Get-Item "$w\hidden.txt").Attributes = 'Hidden'
Set-Content "$w\system.txt" 'x'; (Get-Item "$w\system.txt").Attributes = 'System'
Set-Content "$w\readonly.txt" 'x'; (Get-Item "$w\readonly.txt").Attributes = 'ReadOnly'
New-Item -ItemType Directory "$w\HiddenFolder" | Out-Null; Set-Content "$w\HiddenFolder\in-hidden.txt" 'x'; (Get-Item "$w\HiddenFolder").Attributes = 'Hidden'
# Junction loop and a symlink to a protected folder
cmd /c "mklink /J $w\loop $w" | Out-Null
cmd /c "mklink /J $w\to-windows C:\Windows" | Out-Null
# A folder the user cannot read
New-Item -ItemType Directory "$w\NoAccess" | Out-Null; Set-Content "$w\NoAccess\secret.txt" 'x'
icacls "$w\NoAccess" /deny "$($env:USERNAME):(OI)(CI)(RX)" | Out-Null
# Deep nesting
$d = $w; 1..120 | ForEach-Object { $d = "$d\d" }; [IO.Directory]::CreateDirectory("\\?\$d") | Out-Null; [IO.File]::WriteAllText("\\?\$d\deepest.txt", 'x')
# Empty folder
New-Item -ItemType Directory "$w\Empty" | Out-Null

Set-Settings -Folders $w
Start-App
Start-Sleep -Seconds 2
$rows = @(Get-Rows)
"rows: $($rows.Count)"
$rows | ForEach-Object { '  ' + ($_ -replace [regex]::Escape($w), '') }
foreach ($n in 'café ☕ 日本語.txt', 'emoji 😀.txt', 'song #1 & 100%.txt', '[brackets] {braces}.txt', 'no extension', '.dotfile', 'readonly.txt', 'deep report.txt', 'deepest.txt') {
    Check "listed: $n" ([bool]($rows | Where-Object { $_.EndsWith("\$n") }))
}
foreach ($n in 'hidden.txt', 'system.txt', 'in-hidden.txt', 'secret.txt') { Check "hidden: $n" (-not ($rows | Where-Object { $_.EndsWith("\$n") })) }
Check 'junction to Windows not followed' (-not ($rows | Where-Object { $_ -like '*to-windows*' }))
Check 'loop not followed' (-not ($rows | Where-Object { $_ -like '*\loop\*' }))
Check 'no crash after scan' (-not (Test-Crashed)) (Show-Dialog)

# Preview each odd file (selecting it) and make sure nothing breaks
foreach ($n in 'café ☕ 日本語.txt', 'emoji 😀.txt', 'trailing dot.txt.', 'trailing space.txt ', 'deep report.txt', 'song #1.mp3', 'clip 100%.mp4', 'no extension', 'readonly.txt') {
    Select-Rows $n
    Start-Sleep -Milliseconds 1500
    $preview = Find-El 'ContentHost'
    Check "preview: '$n'" (-not (Test-Crashed)) "$(Get-Texts $preview) $(Show-Dialog)"
    if (Get-Dialog) { Answer-Dialog 'OK' | Out-Null }
}
Select-Rows 'song #1.mp3'; Start-Sleep 2; Save-Shot '03-song-hash'
Select-Rows 'trailing dot.txt.'; Start-Sleep 1; Save-Shot '03-trailing-dot'
