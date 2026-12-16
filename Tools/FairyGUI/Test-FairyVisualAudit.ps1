[CmdletBinding()]
param()

$ErrorActionPreference = 'Stop'
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)
Add-Type -AssemblyName System.Drawing

$compareScript = Join-Path $PSScriptRoot 'Compare-FairyAudit.ps1'
$testRoot = Join-Path ([System.IO.Path]::GetTempPath()) ('gdk-fairy-audit-' + [Guid]::NewGuid().ToString('N'))
$shellExe = if ($PSVersionTable.PSEdition -eq 'Core') {
    Join-Path $PSHOME 'pwsh.exe'
}
else {
    Join-Path $PSHOME 'powershell.exe'
}
$script:assertions = 0

function Assert-True {
    param([bool]$Condition, [string]$Message)
    $script:assertions++
    if (-not $Condition) { throw "Assertion failed: $Message" }
}

function New-VisualFixture {
    param([string]$Name, [int]$Width = 80, [int]$Height = 48)
    $root = Join-Path $testRoot $Name
    $baseline = Join-Path $root 'baseline'
    $current = Join-Path $root 'current'
    [System.IO.Directory]::CreateDirectory($baseline) | Out-Null
    [System.IO.Directory]::CreateDirectory($current) | Out-Null
    $bitmap = New-Object System.Drawing.Bitmap($Width, $Height)
    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try {
            $graphics.Clear([System.Drawing.Color]::FromArgb(20, 40, 60))
        }
        finally {
            $graphics.Dispose()
        }
        $bitmap.Save((Join-Path $baseline 'visual-small.png'), [System.Drawing.Imaging.ImageFormat]::Png)
        $bitmap.Save((Join-Path $current 'visual-small.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $bitmap.Dispose()
    }
    $layout = [ordered]@{ generatedAtUtc = '2026-01-01T00:00:00Z'; screenWidth = $Width; screenHeight = $Height; findingCount = 0 }
    [System.IO.File]::WriteAllText((Join-Path $baseline 'layout-small.json'), ($layout | ConvertTo-Json), $utf8NoBom)
    [System.IO.File]::WriteAllText((Join-Path $current 'layout-small.json'), ($layout | ConvertTo-Json), $utf8NoBom)
    return [pscustomobject]@{ Root = $root; Baseline = $baseline; Current = $current }
}

function Invoke-Compare {
    param($Fixture, [string[]]$ExtraArgs = @())
    $reportPath = Join-Path $Fixture.Root 'report.json'
    $arguments = @('-NoProfile', '-File', $compareScript, '-BaselineDir', $Fixture.Baseline, '-CurrentDir', $Fixture.Current, '-OutputPath', $reportPath) + $ExtraArgs
    $output = & $shellExe @arguments 2>&1
    $exitCode = $LASTEXITCODE
    $report = $null
    if (Test-Path -LiteralPath $reportPath) {
        $report = Get-Content -Raw -LiteralPath $reportPath | ConvertFrom-Json
    }
    return [pscustomobject]@{ ExitCode = $exitCode; Output = ($output -join "`n"); Report = $report; ReportPath = $reportPath }
}

function Set-Pixel {
    param([string]$Path, [int]$X, [int]$Y, [System.Drawing.Color]$Color)
    $temporaryPath = $Path + '.tmp.png'
    $bitmap = New-Object System.Drawing.Bitmap($Path)
    try {
        $bitmap.SetPixel($X, $Y, $Color)
        $bitmap.Save($temporaryPath, [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $bitmap.Dispose()
    }
    Move-Item -LiteralPath $temporaryPath -Destination $Path -Force
}

try {
    $identical = New-VisualFixture 'identical'
    [System.IO.File]::WriteAllText(
        (Join-Path $identical.Current 'layout-small.json'),
        ((Get-Content -Raw -LiteralPath (Join-Path $identical.Current 'layout-small.json')) -replace '2026-01-01T00:00:00Z', '2027-02-02T00:00:00Z'),
        $utf8NoBom)
    $result = Invoke-Compare $identical
    Assert-True ($result.ExitCode -eq 0) "Identical artifacts should pass: $($result.Output)"
    Assert-True ($result.Report.success -eq $true) 'Report should mark identical audit green.'
    Assert-True ($result.Report.visual[0].changedPixels -eq 0) 'Identical screenshots must have zero changed pixels.'
    Assert-True ($result.Report.layouts[0].equal -eq $true) 'generatedAtUtc must be ignored in layout comparison.'

    $pixelChanged = New-VisualFixture 'pixel-changed'
    Set-Pixel (Join-Path $pixelChanged.Current 'visual-small.png') 60 40 ([System.Drawing.Color]::FromArgb(240, 10, 10))
    $result = Invoke-Compare $pixelChanged -ExtraArgs @('-MaxChangedRatio', '0')
    Assert-True ($result.ExitCode -eq 1) 'A changed visible pixel should fail when threshold is zero.'
    Assert-True ($result.Report.success -eq $false) 'Changed pixel should mark report failed.'
    Assert-True ($result.Report.visual[0].changedPixels -eq 1) 'Exactly one changed pixel should be counted.'
    Assert-True (Test-Path -LiteralPath (Join-Path $pixelChanged.Root 'diff/diff-visual-small.png')) 'Diff image should be generated.'

    $ignoredChanged = New-VisualFixture 'ignored-changed'
    Set-Pixel (Join-Path $ignoredChanged.Current 'visual-small.png') 5 5 ([System.Drawing.Color]::FromArgb(240, 10, 10))
    $result = Invoke-Compare $ignoredChanged -ExtraArgs @('-MaxChangedRatio', '0')
    Assert-True ($result.ExitCode -eq 0) 'Changes in the masked top-left region must not fail.'
    Assert-True ($result.Report.visual[0].ignoredPixels -gt 0) 'Masked pixels should be reported.'

    $layoutChanged = New-VisualFixture 'layout-changed'
    $layoutPath = Join-Path $layoutChanged.Current 'layout-small.json'
    $layout = Get-Content -Raw -LiteralPath $layoutPath | ConvertFrom-Json
    $layout.findingCount = 1
    [System.IO.File]::WriteAllText($layoutPath, ($layout | ConvertTo-Json), $utf8NoBom)
    $result = Invoke-Compare $layoutChanged
    Assert-True ($result.ExitCode -eq 1) 'A changed layout report should fail.'
    Assert-True ($result.Report.layouts[0].equal -eq $false) 'Changed layout should report unequal.'

    $sizeChanged = New-VisualFixture 'size-changed'
    $bitmap = New-Object System.Drawing.Bitmap(81, 48)
    try {
        $graphics = [System.Drawing.Graphics]::FromImage($bitmap)
        try { $graphics.Clear([System.Drawing.Color]::FromArgb(20, 40, 60)) } finally { $graphics.Dispose() }
        $bitmap.Save((Join-Path $sizeChanged.Current 'visual-small.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    finally {
        $bitmap.Dispose()
    }
    $result = Invoke-Compare $sizeChanged
    Assert-True ($result.ExitCode -eq 1) 'Screenshot dimension mismatch should fail.'
    Assert-True ($result.Report.visual[0].passed -eq $false) 'Size mismatch should mark visual failed.'

    $missing = New-VisualFixture 'missing'
    Remove-Item -LiteralPath (Join-Path $missing.Current 'layout-small.json')
    $result = Invoke-Compare $missing
    Assert-True ($result.ExitCode -eq 1) 'Missing current artifact should fail.'
    Assert-True ($result.Report.failures[0] -like 'Missing current artifact*') 'Missing artifact should be listed in failures.'

    $summary = [pscustomobject][ordered]@{ success = $true; assertions = $script:assertions; powershell = $PSVersionTable.PSVersion.ToString() }
}
finally {
    $resolvedTestRoot = [System.IO.Path]::GetFullPath($testRoot)
    $temporaryRoot = [System.IO.Path]::GetFullPath([System.IO.Path]::GetTempPath())
    if ($resolvedTestRoot.StartsWith($temporaryRoot, [System.StringComparison]::OrdinalIgnoreCase) -and
        (Test-Path -LiteralPath $resolvedTestRoot)) {
        Remove-Item -LiteralPath $resolvedTestRoot -Recurse -Force
    }
}

$summary | ConvertTo-Json -Compress
