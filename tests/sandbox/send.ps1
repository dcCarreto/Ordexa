# Host side: runs a script inside the sandbox (started by start-sandbox.ps1) and prints its output.
#   .\send.ps1 -File steps\scan.ps1
#   .\send.ps1 -Code 'Get-ChildItem C:\data'
param([string]$File, [string]$Code, [int]$TimeoutSec = 900)
$ErrorActionPreference = 'Stop'
$io = Join-Path $env:TEMP 'OrdexaSandbox'
if (-not (Test-Path "$io\outbox\agent.ready")) { throw 'Sandbox agent is not running. Start it with start-sandbox.ps1.' }

$label = if ($File) { [IO.Path]::GetFileNameWithoutExtension($File) } else { 'inline' }
$name = '{0:yyyyMMdd-HHmmss-fff}_{1}' -f (Get-Date), $label
# Every script starts with the UI helpers loaded.
$body = "[Console]::OutputEncoding = [Text.Encoding]::UTF8; `$OutputEncoding = [Text.Encoding]::UTF8`r`nImport-Module C:\Ordexa\tests\sandbox\ui.psm1 -DisableNameChecking`r`n" + $(if ($File) { Get-Content $File -Raw -Encoding UTF8 } else { $Code })
# Write under another extension, then rename, so the agent never reads a half-written file.
Set-Content "$io\inbox\$name.tmp" $body -Encoding UTF8
Rename-Item "$io\inbox\$name.tmp" "$name.ps1"

$deadline = (Get-Date).AddSeconds($TimeoutSec)
while (-not (Test-Path "$io\outbox\$name.done")) {
    if ((Get-Date) -gt $deadline) { throw "No answer from the sandbox after $TimeoutSec s ($name)." }
    Start-Sleep -Milliseconds 300
}
Get-Content "$io\outbox\$name.out" -Encoding UTF8 -ErrorAction SilentlyContinue
$err = Get-Content "$io\outbox\$name.err" -Raw -Encoding UTF8 -ErrorAction SilentlyContinue
if ($err) { "----- stderr -----"; $err }
"----- exit $(Get-Content "$io\outbox\$name.done") -----"
