# Fresh test data in C:\data (a copy of the fixtures) and a clean app state.
# Smart App Control can switch itself on inside the sandbox mid-session and then blocks the unsigned test build
# ("An Application Control policy has blocked this file"): turn it off here (sandbox only; the host is never touched).
$ci = 'HKLM:\SYSTEM\CurrentControlSet\Control\CI\Policy'
if ((Get-ItemProperty $ci -ErrorAction SilentlyContinue).VerifiedAndReputablePolicyState -ne 0) {
    Set-ItemProperty $ci VerifiedAndReputablePolicyState 0 -Type DWord
    CiTool.exe --refresh | Out-Null
}
Reset-Data
Remove-Item C:\data -Recurse -Force -ErrorAction SilentlyContinue
Copy-Item C:\io\fixtures C:\data -Recurse
Remove-Item C:\dest -Recurse -Force -ErrorAction SilentlyContinue   # other steps create destinations here
New-Item -ItemType Directory -Force C:\dest | Out-Null
# A stray .dll in the picked folder itself must not turn it into a program folder.
Set-Content C:\data\stray.dll 'MZ'
Set-Content C:\data\setup.exe 'MZ'
"data files: $((Get-ChildItem C:\data -Recurse -File).Count)"
