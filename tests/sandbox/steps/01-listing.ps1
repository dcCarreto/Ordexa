# Listing and safety filter: exactly the expected files appear.
Set-Settings -Folders 'C:\data' -Destinations 'C:\dest\Sorted'
Start-App
$rows = @(Get-Rows)
"rows: $($rows.Count)"

$mustHide = 'stray.dll', 'visible-setup.exe', 'engine.dll', 'game.exe', 'config.json', 'save.dat', 'library.dll', 'driver.sys', 'desktop.ini', 'Thumbs.db',
    'shortcut.lnk', 'download.crdownload', 'partial.part', 'temp.tmp', 'inside.txt'
foreach ($n in $mustHide) { Check "hidden: $n" (-not ($rows | Where-Object { $_ -like "*\$n" })) }
foreach ($n in 'setup.exe', 'soundtrack.wav', 'manual-copy.pdf', 'report.docx', 'empty.txt') {
    Check "listed: $n" ([bool]($rows | Where-Object { $_ -like "*\$n" }))
}
Check 'missing destination is not created silently' (-not (Test-Path 'C:\dest\Sorted'))
Save-Shot '01-listing'
Check 'no crash' (-not (Test-Crashed))
