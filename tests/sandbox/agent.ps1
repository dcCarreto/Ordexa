# Runs inside Windows Sandbox (started by the .wsb LogonCommand).
# Executes every script that send.ps1 drops in C:\io\inbox and writes its output to C:\io\outbox.
$inbox = 'C:\io\inbox'
$outbox = 'C:\io\outbox'
$work = 'C:\work\cmd'
New-Item -ItemType Directory -Force $inbox, $outbox, $work, "$outbox\shots" | Out-Null
Set-Content "$outbox\agent.ready" (Get-Date -Format o)

while ($true) {
    foreach ($file in Get-ChildItem $inbox -Filter *.ps1 | Sort-Object Name) {
        $name = $file.BaseName
        $script = Join-Path $work $file.Name
        Move-Item $file.FullName $script -Force
        # A separate process per script, so a crash or hang never kills the agent.
        $p = Start-Process powershell -PassThru -WindowStyle Hidden `
            -ArgumentList '-NoProfile', '-ExecutionPolicy', 'Bypass', '-File', $script `
            -RedirectStandardOutput "$outbox\$name.out" -RedirectStandardError "$outbox\$name.err"
        if (-not $p.WaitForExit(15 * 60 * 1000)) {
            $p.Kill()
            Add-Content "$outbox\$name.err" 'TIMEOUT: killed after 15 minutes'
        }
        Set-Content "$outbox\$name.done" $p.ExitCode
    }
    Start-Sleep -Milliseconds 300
}
