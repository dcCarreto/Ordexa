# Host side: runs every sandbox step in order and prints a PASS/FAIL summary (sandbox must be started).
#   .\tests\sandbox\run-all.ps1            all steps
#   .\tests\sandbox\run-all.ps1 -Skip 10   without the slow 50,000-file stress test
param([string[]]$Skip = @())
$steps = Get-ChildItem "$PSScriptRoot\steps\*.ps1" | Sort-Object { $_.Name -ne 'unit-tests.ps1' }, Name |
    Where-Object { $n = $_.Name; -not ($Skip | Where-Object { $n -like "$_*" }) }
$failed = 0; $passed = 0
foreach ($step in $steps) {
    $out = & "$PSScriptRoot\send.ps1" -File $step.FullName
    $p = @($out | Where-Object { $_ -match '^PASS' }).Count
    $f = @($out | Where-Object { $_ -match '^FAIL|^Failed!|TIMEOUT' })
    if ($step.Name -eq 'unit-tests.ps1') {
        $p = if ($out -match 'Passed!') { 1 } else { 0 }
        $f = @($out | Where-Object { $_ -match '^\s*Failed!|\berror\b' }) + @(if (-not ($out -match 'Passed!|Failed!')) { 'unit tests did not run' })
    }
    $passed += $p; $failed += $f.Count
    '{0,-28} {1,4} passed {2,3} failed' -f $step.Name, $p, $f.Count
    $f | ForEach-Object { "    $_" }
}
"TOTAL: $passed passed, $failed failed"
