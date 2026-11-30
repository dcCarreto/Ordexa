# Closing mid-copy, but the copy finishes while the "close anyway?" question is still on screen: Yes must close the app.
$c = 'C:\closerace'
Stop-App
Remove-Item $c -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$c\in", "$c\dest" | Out-Null
$chunk = New-Object byte[] (4MB); (New-Object Random 2).NextBytes($chunk)
$f = [IO.File]::Create("$c\in\big.bin"); foreach ($i in 1..200) { $f.Write($chunk, 0, $chunk.Length) }; $f.Dispose()   # 800 MB
Set-Settings -Folders "$c\in" -Destinations "$c\dest"
Start-App
Select-Rows 'big.bin'
(Find-El 'Copy selected files here' $CT::Button).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke()
Start-Sleep -Milliseconds 200
(Get-MainWindow).GetCurrentPattern([System.Windows.Automation.WindowPattern]::Pattern).Close()
$msg = Wait-Until { $d = Show-Dialog; if ($d -match 'still being processed') { $d } } 5
Check 'asks before closing mid-copy' ([bool]$msg) (Show-Dialog)
# let the copy finish while the question waits
Wait-Until { (Get-Item "$c\dest\big.bin" -ErrorAction SilentlyContinue).Length -eq 800MB } 60 | Out-Null
Start-Sleep 3
Answer-Dialog 'Yes' | Out-Null
Check 'Yes closes the app even though the copy already finished' ([bool](Wait-Until { -not (Get-App) } 15))
Check 'copy recorded in the history' ((Get-Content "$DataDir\history.json" -Raw -ErrorAction SilentlyContinue) -match 'big\.bin')
