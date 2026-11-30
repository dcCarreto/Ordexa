# Publishes Ordexa (self-contained, no .NET install needed) and compiles the installer into dist\.
# Requires Inno Setup 6: winget install JRSoftware.InnoSetup
$ErrorActionPreference = "Stop"
$root = Split-Path $PSScriptRoot -Parent

# No tests here: they use the real Recycle Bin, so they run in Windows Sandbox (tests\sandbox) and on GitHub (CI).

Remove-Item "$root\publish" -Recurse -Force -ErrorAction SilentlyContinue
dotnet publish "$root\src\Ordexa.App" -c Release -r win-x64 --self-contained -o "$root\publish"
if ($LASTEXITCODE -ne 0) { throw "Publish failed." }

$iscc = @("${env:ProgramFiles(x86)}\Inno Setup 6\ISCC.exe", "$env:ProgramFiles\Inno Setup 6\ISCC.exe", "$env:LOCALAPPDATA\Programs\Inno Setup 6\ISCC.exe") |
    Where-Object { Test-Path $_ } | Select-Object -First 1
if (-not $iscc) { throw "Inno Setup 6 not found. Install it with: winget install JRSoftware.InnoSetup" }

& $iscc "$root\installer\Ordexa.iss"
if ($LASTEXITCODE -ne 0) { throw "Installer compilation failed." }
Get-ChildItem "$root\dist\*.exe" | ForEach-Object { "Installer: $($_.FullName)" }
