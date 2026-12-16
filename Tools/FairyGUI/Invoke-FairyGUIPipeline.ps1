[CmdletBinding()]
param(
    [string]$RepoRoot = (Join-Path $PSScriptRoot '..\..'),
    [string]$UnityProject = 'Unity',
    [switch]$SkipLuban
)

$ErrorActionPreference = 'Stop'

$repoRoot = [System.IO.Path]::GetFullPath($RepoRoot)
$binDir = Join-Path $repoRoot 'Bin'
$toolExe = Join-Path $binDir 'Tool.exe'
$formConfigGenerator = Join-Path $PSScriptRoot 'Generate-FairyUIFormConfig.ps1'
$descriptorGenerator = Join-Path $PSScriptRoot 'Generate-FairyUIFormDescriptors.ps1'
$runtimeManifestGenerator = Join-Path $PSScriptRoot 'Generate-FairyRuntimeManifest.ps1'
$localizationGenerator = Join-Path $PSScriptRoot 'Generate-FairyLocalizationXml.ps1'
$projectValidator = Join-Path $PSScriptRoot 'Test-GDKProject.ps1'
$packageBinderRegistryGenerator = Join-Path $PSScriptRoot 'Generate-FairyPackageBinderRegistry.ps1'
$unityProject = [System.IO.Path]::GetFullPath((Join-Path $repoRoot $UnityProject))
$bridgeSession = Join-Path $repoRoot '.agents/skills/gdk-development-workflow/scripts/bridge_session.py'

if (-not $SkipLuban) {
    if (-not (Test-Path -LiteralPath $toolExe -PathType Leaf)) {
        throw "Tool.exe not found: $toolExe"
    }

    Push-Location $binDir
    try {
        & $toolExe --AppType=ExcelExporter --Console=1
        if ($LASTEXITCODE -ne 0) {
            throw "Luban ExcelExporter failed with exit code $LASTEXITCODE."
        }
    }
    finally {
        Pop-Location
    }
}

if (-not (Test-Path -LiteralPath $projectValidator -PathType Leaf)) {
    throw "FairyGUI project validator not found: $projectValidator"
}
& $projectValidator -ProjectPath (Join-Path $repoRoot 'Design/FairyGUI/GDK_FGUI')

if (-not (Test-Path -LiteralPath $formConfigGenerator -PathType Leaf)) {
    throw "UI form config generator not found: $formConfigGenerator"
}
& $formConfigGenerator

if (-not (Test-Path -LiteralPath $descriptorGenerator -PathType Leaf)) {
    throw "Descriptor generator not found: $descriptorGenerator"
}
& $descriptorGenerator

if (-not (Test-Path -LiteralPath $runtimeManifestGenerator -PathType Leaf)) {
    throw "Runtime manifest generator not found: $runtimeManifestGenerator"
}
& $runtimeManifestGenerator

if (-not (Test-Path -LiteralPath $localizationGenerator -PathType Leaf)) {
    throw "Localization XML generator not found: $localizationGenerator"
}
& $localizationGenerator

if (-not (Test-Path -LiteralPath $packageBinderRegistryGenerator -PathType Leaf)) {
    throw "FairyGUI package binder registry generator not found: $packageBinderRegistryGenerator"
}
& $packageBinderRegistryGenerator -ProjectPath (Join-Path $repoRoot 'Design/FairyGUI/GDK_FGUI')

if (-not (Test-Path -LiteralPath $bridgeSession -PathType Leaf)) {
    throw "Unity Agent Bridge session script not found: $bridgeSession"
}
if (-not (Test-Path -LiteralPath (Join-Path $unityProject 'Assets') -PathType Container)) {
    throw "Unity project not found: $unityProject"
}

$bridgeInput = @(
    '{"command":"list_commands","params":{}}',
    '{"command":"refresh","params":{}}',
    '{"action":"quit"}'
) -join "`n"
$bridgeInput | python $bridgeSession --project $unityProject --ack-contract
if ($LASTEXITCODE -ne 0) {
    throw "Unity Agent Bridge refresh failed with exit code $LASTEXITCODE."
}

[pscustomobject][ordered]@{
    success = $true
    repoRoot = $repoRoot
    lubanSkipped = [bool]$SkipLuban
    formConfigGenerator = $formConfigGenerator
    descriptorGenerator = $descriptorGenerator
    runtimeManifestGenerator = $runtimeManifestGenerator
    packageBinderRegistryGenerator = $packageBinderRegistryGenerator
    unityProject = $unityProject
} | ConvertTo-Json -Depth 100
