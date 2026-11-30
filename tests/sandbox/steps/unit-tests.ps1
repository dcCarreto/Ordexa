# Core xUnit tests (they use the Recycle Bin, so they only run here).
# This step runs first: 00-setup turns off Smart App Control, which otherwise blocks the unsigned test DLLs
# ("Failed to load extensions from file …testadapter.dll" and no tests run).
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
$env:DOTNET_CLI_HOME = 'C:\work\dotnethome'; $env:DOTNET_NOLOGO = '1'; $env:DOTNET_SKIP_FIRST_TIME_EXPERIENCE = '1'; $env:DOTNET_CLI_TELEMETRY_OPTOUT = '1'
Remove-Item C:\work\tests -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item C:\Ordexa\tests\Ordexa.Core.Tests\bin\Release\net10.0-windows C:\work\tests -Recurse -Force
& C:\dotnet\dotnet.exe test C:\work\tests\Ordexa.Core.Tests.dll --results-directory C:\work\tr 2>&1 |
    Where-Object { $_ -match 'Passed!|Failed|error|Assert|at Ordexa|extensions' } | Select-Object -First 40
