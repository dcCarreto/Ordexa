# Destination dialog: every kind of wrong input must be explained and must never reach the disk.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
Set-Content C:\dest\a-file.txt 'x'
Set-Settings -Folders 'C:\data'
Start-App

function Try-Destination([string]$Location, [string]$Name, [string]$Expect) {
    Invoke-Button 'Add destination' | Out-Null
    $d = Wait-Until { Get-Dialog } 5
    if (-not $d) { return Check "dialog opens ($Location | $Name)" $false }
    Set-Text 'LocationBox' $Location $d | Out-Null
    $t = [Diagnostics.Stopwatch]::StartNew()
    Set-Text 'NameBox' $Name $d | Out-Null
    $ms = $t.ElapsedMilliseconds
    $err = (Find-El 'ErrorText' $null $d).Current.Name
    $res = (Find-El 'ResultText' $null $d).Current.Name
    $ok = (Find-El 'OkButton' $null $d).Current.IsEnabled
    $state = if ($ok) { 'ok' } elseif ($err) { 'error' } else { 'disabled' }
    $label = "'$Location' + '$($Name.Substring(0, [Math]::Min(30, $Name.Length)))'"
    Check "$label -> $Expect" ($state -eq $Expect) "got $state ($ms ms) err='$err' result='$res'"
    Answer-Dialog 'Cancel' | Out-Null
}

Try-Destination '' 'x' 'disabled'
Try-Destination 'C:\dest' '' 'disabled'
Try-Destination 'relative' 'x' 'error'
Try-Destination 'C:' 'x' 'error'
Try-Destination 'C:\Windows' 'x' 'error'
Try-Destination 'C:\Program Files' 'x' 'error'
Try-Destination $env:LOCALAPPDATA 'x' 'error'
Try-Destination 'C:\dest' 'a?b' 'error'
Try-Destination 'C:\dest' 'a\b' 'error'
Try-Destination 'C:\dest' 'CON' 'error'
Try-Destination 'C:\dest' 'con.txt' 'error'
Try-Destination 'C:\dest' 'name.' 'error'
Try-Destination 'C:\dest' '..' 'error'
Try-Destination 'C:\dest' ('x' * 300) 'error'
Try-Destination 'C:\a|b' 'x' 'error'
Try-Destination 'Z:\' 'x' 'error'
Try-Destination 'C:\dest\a-file.txt' 'x' 'error'
Try-Destination 'C:\dest\a-file.txt\sub' 'x' 'error'
Try-Destination '\\nonexistent-server\share' 'x' 'ok' # not probed while typing (would freeze); Save must explain the failure
Invoke-Button 'Add destination' | Out-Null
$d = Wait-Until { Get-Dialog } 5
Set-Text 'LocationBox' '\\nonexistent-server\share' $d | Out-Null; Set-Text 'NameBox' 'x' $d | Out-Null
Answer-Dialog 'Save' | Out-Null
$msg = Show-Dialog
Check 'unreachable network destination explained on save' ($msg -ne 'no dialog' -and -not (Test-Crashed)) $msg
Answer-Dialog 'OK' | Out-Null
Try-Destination 'C:\' 'Sorted' 'ok'
Try-Destination 'C:\dest\' '  Spaced  ' 'ok'

# Save a real one, then try to add it again (also with different case and a trailing slash)
Invoke-Button 'Add destination' | Out-Null
$d = Wait-Until { Get-Dialog } 5
Set-Text 'LocationBox' 'C:\dest' $d | Out-Null; Set-Text 'NameBox' 'Sorted' $d | Out-Null
Answer-Dialog 'Save' | Out-Null
Check 'destination folder created' (Test-Path C:\dest\Sorted)
Check 'destination saved in settings' ((Get-Content "$DataDir\settings.json" -Raw) -match 'Sorted')
Try-Destination 'C:\DEST' 'sorted' 'error'
Try-Destination 'C:\dest\' 'Sorted' 'error'
Check 'no crash' (-not (Test-Crashed)) (Show-Dialog)
Save-Shot '05-destinations'
