# Batch rename window: live validation of bad input, apply, undo.
$br = 'C:\br'
Remove-Item $br -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory "$br\x", "$br\y" | Out-Null
'one', 'two', 'three' | ForEach-Object { Set-Content "$br\x\$_.txt" $_ }
Set-Content "$br\y\one.txt" 'other folder'   # same name in another folder: allowed
Set-Content "$br\x\taken_001.txt" 'not selected'
Set-Settings -Folders $br
Start-App

function Open-BatchRename([string[]]$Files) {
    Select-Rows $Files | Out-Null
    Invoke-Button 'Batch rename…' | Out-Null
    Wait-Until { Get-Dialog } 5
}
function Try-Options($d, [hashtable]$Values, [string]$Label, [bool]$ExpectApply) {
    foreach ($k in $Values.Keys) {
        if ($k -eq 'RegexBox') { Set-Check 'RegexBox' $Values[$k] $d } else { Set-Text $k $Values[$k] $d | Out-Null }
    }
    Start-Sleep -Milliseconds 300
    $apply = (Find-El 'ApplyButton' $null $d).Current.IsEnabled
    $summary = (Find-El 'SummaryText' $null $d).Current.Name
    Check $Label ($apply -eq $ExpectApply) "apply=$apply summary='$summary'"
}

$d = Open-BatchRename 'x\one.txt', 'two.txt', 'three.txt'
Try-Options $d @{ PatternBox = '{name}' } 'unchanged names: nothing to apply' $false
Try-Options $d @{ PatternBox = 'same' } 'all to the same name: blocked' $false
Try-Options $d @{ PatternBox = 'a?b' } 'invalid characters: blocked' $false
Try-Options $d @{ PatternBox = '{date:%}' } 'bad date format: blocked, no crash' $false
Try-Options $d @{ PatternBox = '{n:D999999999999}' } 'bad number format: blocked, no crash' $false
Try-Options $d @{ PatternBox = 'CON' } 'reserved name: blocked' $false
Try-Options $d @{ PatternBox = '' } 'empty pattern: blocked' $false
Try-Options $d @{ PatternBox = 'taken_{n:000}' } 'name of an unselected file: blocked' $false
Try-Options $d @{ PatternBox = '{name}'; FindBox = '('; RegexBox = $true } 'invalid regex: blocked' $false
Try-Options $d @{ FindBox = '(a+)+$'; ReplaceBox = 'x' } 'regex that matches nothing: no freeze, nothing to apply' $false
Try-Options $d @{ FindBox = ''; RegexBox = $false; StartBox = 'abc' } 'non-numeric counter start: tolerated' $false
Try-Options $d @{ PatternBox = 'file_{n:000}'; StartBox = '-5' } 'negative counter: allowed' $true
Try-Options $d @{ PatternBox = '{name}'; PrefixBox = ('p' * 260) } 'too long: blocked' $false
Try-Options $d @{ PrefixBox = ''; StartBox = '1'; PatternBox = 'Trip_{n:00}_{name}' } 'valid pattern: apply enabled' $true
Check 'no crash while typing' (-not (Test-Crashed)) (Show-Dialog)
Save-Shot '07-batch-rename'
(Find-El 'ApplyButton' $null $d).GetCurrentPattern([System.Windows.Automation.InvokePattern]::Pattern).Invoke(); Start-Sleep 1.5
$names = (Get-ChildItem "$br\x" -File | ForEach-Object Name | Sort-Object) -join ','
Check 'renamed on disk' ($names -eq 'taken_001.txt,Trip_01_one.txt,Trip_02_two.txt,Trip_03_three.txt') $names

# Same names in two folders renamed together: fine (different folders)
Invoke-Button 'Undo' | Out-Null; Start-Sleep 1.5
$names = (Get-ChildItem "$br\x" -File | ForEach-Object Name | Sort-Object) -join ','
Check 'undo batch rename' ($names -eq 'one.txt,taken_001.txt,three.txt,two.txt') $names
$d = Open-BatchRename 'x\one.txt', 'y\one.txt'
Try-Options $d @{ PatternBox = 'renamed' } 'same new name in different folders: allowed' $true
Answer-Dialog 'Cancel' | Out-Null
Check 'no crash at the end' (-not (Test-Crashed)) (Show-Dialog)
