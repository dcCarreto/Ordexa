# Preview every good and broken fixture: the app must show something sensible and never crash or freeze.
& C:\Ordexa\tests\sandbox\steps\00-setup.ps1 | Out-Null
Set-Settings -Folders 'C:\data\Good', 'C:\data\Broken'
Start-App

function Describe-Preview {
    $host_ = Find-El 'Preview'
    if (-not $host_) { return 'no preview panel' }
    $parts = @()
    foreach ($e in $host_.FindAll($Scope::Descendants, [System.Windows.Automation.Condition]::TrueCondition)) {
        $c = $e.Current
        switch ($c.ControlType.ProgrammaticName) {
            'ControlType.Edit' { $v = $e.GetCurrentPattern([System.Windows.Automation.ValuePattern]::Pattern).Current.Value; $parts += "text[$($v.Length)]: " + ($v.Substring(0, [Math]::Min(60, $v.Length)) -replace '\s+', ' ') }
            'ControlType.Image' { $parts += "image $([int]$c.BoundingRectangle.Width)x$([int]$c.BoundingRectangle.Height)" }
            'ControlType.DataGrid' { $parts += 'grid' }
            'ControlType.Document' { $parts += 'document' }
            'ControlType.Text' { if ($c.Name -and $c.AutomationId -notin 'FileName', 'TypeText', 'SizeText', 'ModifiedText', 'CreatedText', 'FolderText') { $parts += "'$($c.Name)'" } }
        }
    }
    ($parts | Where-Object { $_ -notmatch "^'(Type|Size|Modified|Created|Folder)'$" } | Select-Object -Unique -First 6) -join ' ; '
}

$files = Get-Rows | ForEach-Object { Split-Path $_ -Leaf }
$previewEl = Find-El 'Preview'   # once: Find-El walks the whole window, slow while a big sheet is shown
foreach ($n in $files) {
    $t = [Diagnostics.Stopwatch]::StartNew()
    Select-Rows $n
    $selectMs = $t.ElapsedMilliseconds
    # wait for the loading text to go away (max 10 s); a cheap lookup: walking a big sheet's grid via UI Automation takes seconds
    $loadingOrContent = New-Object System.Windows.Automation.OrCondition (Prop $AE::NameProperty 'Loading preview…'),
        (Prop $AE::ControlTypeProperty $CT::DataGrid), (Prop $AE::ControlTypeProperty $CT::Edit), (Prop $AE::ControlTypeProperty $CT::Document)
    Wait-Until { -not ($previewEl.FindFirst($Scope::Descendants, $loadingOrContent) | Where-Object { $_.Current.Name -eq 'Loading preview…' }) } 10 | Out-Null
    $ms = $t.ElapsedMilliseconds
    $d = Describe-Preview
    $crashed = Test-Crashed
    Check "preview $n" (-not $crashed -and $d -and $d -notmatch 'Loading' -and $ms - $selectMs -lt 5000) "(select $selectMs ms + preview $($ms - $selectMs) ms) -> $d"
    if ($crashed) { Show-Dialog; Save-Shot "04-crash-$n"; Answer-Dialog 'OK' | Out-Null }
}
foreach ($n in 'utf16.txt', 'big.txt', 'wide.xlsx', 'slides.pptx', 'large-photo.jpg', 'truncated-photo.png', 'binary.txt') {
    Select-Rows $n; Start-Sleep 2; Save-Shot "04-$n" | Out-Null
}
$p = Get-App; "memory: $([int]($p.WorkingSet64 / 1MB)) MB"
Check 'previews: memory stays under 1 GB' ($p -and $p.WorkingSet64 -lt 1GB) "$([int]($p.WorkingSet64 / 1MB)) MB"
Check 'previews: no crash at the end' (-not (Test-Crashed)) (Show-Dialog)
