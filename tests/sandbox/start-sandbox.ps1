# Builds Ordexa, generates test files and opens Windows Sandbox with an agent that runs scripts sent by send.ps1.
# Nothing runs on this machine except the build: tests, the app and the installer run inside the disposable sandbox.
# Requires the Windows Sandbox feature (admin, once):
#   Enable-WindowsOptionalFeature -Online -FeatureName Containers-DisposableClientVM -All
param([switch]$NoBuild)
$ErrorActionPreference = 'Stop'
$repo = (Resolve-Path "$PSScriptRoot\..\..").Path
$io = Join-Path $env:TEMP 'OrdexaSandbox'
$sandboxExe = "$env:windir\System32\WindowsSandbox.exe"
if (-not (Test-Path $sandboxExe)) { throw 'Windows Sandbox is not enabled (see the comment at the top of this script).' }

if (-not $NoBuild) {
    dotnet build "$repo\tests\Ordexa.Core.Tests" -c Release
    if ($LASTEXITCODE) { throw 'Test build failed.' }
    dotnet publish "$repo\src\Ordexa.App" -c Release -r win-x64 --self-contained -o "$repo\publish"
    if ($LASTEXITCODE) { throw 'Publish failed.' }
}

# Exchange folder (the only writable folder the sandbox sees). Recreated on every start.
Remove-Item $io -Recurse -Force -ErrorAction SilentlyContinue
New-Item -ItemType Directory -Force "$io\inbox", "$io\outbox", "$io\fixtures" | Out-Null

# --file: works from any current folder (from inside a project folder, plain "dotnet run" would pick that project)
dotnet run --file "$PSScriptRoot\fixtures.cs" -- "$io\fixtures"
if ($LASTEXITCODE) { throw 'Fixture generation failed.' }
if (Get-Command ffmpeg -ErrorAction SilentlyContinue) {
    $good = "$io\fixtures\Good"
    ffmpeg -loglevel error -f lavfi -i testsrc=duration=3:size=320x240:rate=15 -f lavfi -i sine=frequency=440:duration=3 -c:v libx264 -pix_fmt yuv420p -c:a aac -shortest "$good\clip.mp4"
    ffmpeg -loglevel error -f lavfi -i testsrc=duration=2:size=320x240:rate=15 -c:v wmv2 "$good\clip.wmv"
    ffmpeg -loglevel error -f lavfi -i sine=frequency=330:duration=2 "$good\song.mp3"
    ffmpeg -loglevel error -f lavfi -i testsrc2=size=4000x3000 -frames:v 1 "$good\large-photo.jpg"
    ffmpeg -loglevel error -f lavfi -i testsrc2=size=640x480 -frames:v 1 "$good\photo.png"
    ffmpeg -loglevel error -f lavfi -i testsrc2=size=320x240:rate=5 -t 1 "$good\animated.gif"
    ffmpeg -loglevel error -f lavfi -i testsrc2=size=640x480 -frames:v 1 "$good\photo.webp"
    ffmpeg -loglevel error -f lavfi -i testsrc2=size=320x240 -frames:v 1 "$good\photo.bmp"
    $png = [IO.File]::ReadAllBytes("$good\photo.png")
    [IO.File]::WriteAllBytes("$io\fixtures\Broken\truncated-photo.png", $png[0..($png.Length / 2)])
}

$wsb = "$io\Ordexa.wsb"
@"
<Configuration>
  <MappedFolders>
    <MappedFolder><HostFolder>$repo</HostFolder><SandboxFolder>C:\Ordexa</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$io</HostFolder><SandboxFolder>C:\io</SandboxFolder><ReadOnly>false</ReadOnly></MappedFolder>
    <MappedFolder><HostFolder>$env:ProgramFiles\dotnet</HostFolder><SandboxFolder>C:\dotnet</SandboxFolder><ReadOnly>true</ReadOnly></MappedFolder>
  </MappedFolders>
  <LogonCommand><Command>powershell -NoProfile -ExecutionPolicy Bypass -WindowStyle Minimized -File C:\Ordexa\tests\sandbox\agent.ps1</Command></LogonCommand>
  <Networking>Disable</Networking>
  <ClipboardRedirection>Disable</ClipboardRedirection>
  <MemoryInMB>8192</MemoryInMB>
</Configuration>
"@ | Set-Content $wsb -Encoding UTF8

Start-Process $sandboxExe $wsb
$deadline = (Get-Date).AddMinutes(3)
while (-not (Test-Path "$io\outbox\agent.ready")) {
    if ((Get-Date) -gt $deadline) { throw 'The sandbox started but the agent did not report in.' }
    Start-Sleep -Seconds 1
}
"Sandbox ready. Send scripts with: $PSScriptRoot\send.ps1 -File <script> | -Code <text>"
