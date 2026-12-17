#Requires -Version 7.0
<#
.SYNOPSIS
    Runs the deterministic GDK guard gates that do not require a Unity Editor session.
.DESCRIPTION
    Gate 1: builds and runs the Roslyn analyzer regression suite (ET0700-ET0705, ET0800).
    Gate 2: regenerates the FairyGUI UI config outputs in memory and fails on drift.
    Gate 3: regenerates the FairyGUI form descriptors in memory and fails on drift, missing files, or output collisions.
    Gate 4: runs the repository change guard for changed paths.
    Unity compilation/play-mode evidence still has to be collected separately through AgentBridge.
.PARAMETER Base
    Git ref used for committed-diff validation (passed to validate_changes.py --base).
    Omit to validate the current working tree.
.PARAMETER Strict
    Treat change-guard warnings as failures.
.PARAMETER SkipGuard
    Skips only gate 4 (the repository change guard); gates 1-3 still run.
#>
param(
    [string]$Base,
    [switch]$Strict,
    [switch]$SkipGuard
)

$ErrorActionPreference = 'Stop'
$repoRoot = (Resolve-Path (Join-Path $PSScriptRoot '..\..')).Path
$originalLocation = Get-Location
Set-Location $repoRoot
try {
    Write-Host '[1/4] Roslyn analyzer regression tests' -ForegroundColor Cyan
    & dotnet run --project (Join-Path $repoRoot 'Share\Analyzer.Tests\Share.Analyzer.Tests.csproj') -c Release -v q --nologo
    if ($LASTEXITCODE -ne 0) {
        throw "Analyzer regression tests failed with exit code $LASTEXITCODE."
    }

    Write-Host '[2/4] FairyGUI generated config drift check' -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot '..\FairyGUI\Generate-FairyUIFormConfig.ps1') -Check
    if (-not $?) {
        throw 'FairyGUI generated config is out of date. Run Tools/FairyGUI/Generate-FairyUIFormConfig.ps1.'
    }

    Write-Host '[3/4] FairyGUI generated descriptor drift check' -ForegroundColor Cyan
    & (Join-Path $PSScriptRoot '..\FairyGUI\Generate-FairyUIFormDescriptors.ps1') -Check
    if (-not $?) {
        throw 'FairyGUI generated descriptors are out of date. Run Tools/FairyGUI/Generate-FairyUIFormDescriptors.ps1.'
    }

    if (-not $SkipGuard) {
        Write-Host '[4/4] Repository change guard' -ForegroundColor Cyan
        $guardArgs = @((Join-Path $repoRoot '.agents\skills\gdk-development-workflow\scripts\validate_changes.py'))
        if ($Base) { $guardArgs += @('--base', $Base) }
        if ($Strict) { $guardArgs += '--strict' }
        & python @guardArgs
        if ($LASTEXITCODE -ne 0) {
            throw "Change guard failed with exit code $LASTEXITCODE."
        }
    }
    else {
        Write-Host '[4/4] Repository change guard skipped (-SkipGuard)' -ForegroundColor Yellow
    }

    Write-Host 'GDK deterministic guards passed.' -ForegroundColor Green
}
finally {
    Set-Location $originalLocation
}
