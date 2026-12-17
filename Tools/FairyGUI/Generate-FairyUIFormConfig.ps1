[CmdletBinding()]
param(
    [string]$ConfigPath = (Join-Path $PSScriptRoot '../../Design/FairyGUI/ui_config.json'),
    [string]$FormConfigPath = (Join-Path $PSScriptRoot '../../Unity/Assets/Scripts/Game/UI/FairyGUI/Generated/FairyUIFormConfig.Generated.cs'),
    [string]$UiIdPath = (Join-Path $PSScriptRoot '../../Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/UGFUIFormId.cs'),
    [string]$ComponentRegistryPath = (Join-Path $PSScriptRoot '../../Unity/Assets/Scripts/Game/ET/Code/ModelView/Client/Generate/UGF/FairyUIFormComponentRegistry.Generated.cs'),
    [switch]$Check
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)

function Get-NormalizedText {
    param([Parameter(Mandatory)][string]$Text)
    $normalized = ($Text -replace "`r`n", "`n") -replace "`r", "`n"
    return $normalized.TrimEnd([char[]]"`n") + "`n"
}

function Get-RequiredField {
    param(
        [Parameter(Mandatory)]$Row,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Context
    )
    $property = $Row.PSObject.Properties[$Name]
    if ($null -eq $property -or $null -eq $property.Value) {
        throw "$Context is missing required property '$Name'."
    }
    return $property.Value
}

function Get-RequiredString {
    param(
        [Parameter(Mandatory)]$Row,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Context
    )
    $value = Get-RequiredField $Row $Name $Context
    if ($value -isnot [string] -or [string]::IsNullOrWhiteSpace($value)) {
        throw "$Context property '$Name' must be a non-empty string."
    }
    return [string]$value
}

function Get-RequiredBoolean {
    param(
        [Parameter(Mandatory)]$Row,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Context
    )
    $value = Get-RequiredField $Row $Name $Context
    if ($value -isnot [bool]) {
        throw "$Context property '$Name' must be a boolean."
    }
    return [bool]$value
}

function Get-RequiredPositiveInt32 {
    param(
        [Parameter(Mandatory)]$Row,
        [Parameter(Mandatory)][string]$Name,
        [Parameter(Mandatory)][string]$Context
    )
    $value = Get-RequiredField $Row $Name $Context
    if (($value -isnot [int] -and $value -isnot [long]) -or
        [long]$value -le 0 -or [long]$value -gt [int]::MaxValue) {
        throw "$Context property '$Name' must be a positive 32-bit integer."
    }
    return [int]$value
}

function ConvertTo-CSharpLiteral {
    param([AllowEmptyString()][string]$Value)
    $escaped = $Value.Replace('\', '\\').Replace('"', '\"').Replace("`r", '\r').Replace("`n", '\n').Replace("`t", '\t')
    return '"' + $escaped + '"'
}

function ConvertTo-XmlText {
    param([AllowEmptyString()][string]$Value)
    return $Value.Replace('&', '&amp;').Replace('<', '&lt;').Replace('>', '&gt;')
}

$configFull = [System.IO.Path]::GetFullPath($ConfigPath)
if (-not (Test-Path -LiteralPath $configFull -PathType Leaf)) {
    throw "UI config is missing: $configFull"
}

try {
    $rawRows = Get-Content -Raw -LiteralPath $configFull | ConvertFrom-Json -NoEnumerate
}
catch {
    throw "UI config JSON is invalid: $($_.Exception.Message)"
}

if ($rawRows -isnot [System.Array]) {
    throw "UI config must be a JSON array of UI entries: $configFull"
}

$rows = @()
$seenIds = [System.Collections.Generic.HashSet[int]]::new()
$seenNames = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)
$seenAssets = [System.Collections.Generic.HashSet[string]]::new([System.StringComparer]::OrdinalIgnoreCase)

foreach ($rawRow in @($rawRows)) {
    $context = 'UI config row'
    $id = Get-RequiredPositiveInt32 $rawRow 'Id' $context
    $context = "UI config entry '$id'"
    $csName = Get-RequiredString $rawRow 'CSName' $context
    $desc = Get-RequiredString $rawRow 'Desc' $context
    $assetName = Get-RequiredString $rawRow 'AssetName' $context
    $descriptorFileName = [System.IO.Path]::GetFileName($assetName.Replace('\', '/'))
    if ([string]::IsNullOrWhiteSpace($descriptorFileName)) {
        throw "$context property 'AssetName' must resolve to a descriptor file name."
    }
    $descriptorAssetName = "Assets/Res/UI/FairyGUI/$descriptorFileName.json"
    $groupName = Get-RequiredString $rawRow 'UIGroupName' $context
    $packageName = Get-RequiredString $rawRow 'PackageName' $context
    $componentName = Get-RequiredString $rawRow 'ComponentName' $context
    $componentType = Get-RequiredString $rawRow 'ComponentType' $context
    $allowMulti = Get-RequiredBoolean $rawRow 'AllowMultiInstance' $context
    $pauseCovered = Get-RequiredBoolean $rawRow 'PauseCoveredUIForm' $context
    $fullScreen = Get-RequiredBoolean $rawRow 'FullScreen' $context
    if ($csName -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') {
        throw "$context property 'CSName' must be a valid C# identifier."
    }
    if ($componentType -notmatch '^[A-Za-z_][A-Za-z0-9_]*$') {
        throw "$context property 'ComponentType' must be a valid C# identifier."
    }
    if (-not $seenIds.Add($id)) {
        throw "Duplicate UI Id '$id'."
    }
    if (-not $seenNames.Add($csName)) {
        throw "Duplicate UI CSName '$csName'."
    }
    if (-not $seenAssets.Add($assetName)) {
        throw "Duplicate UI AssetName '$assetName'."
    }
    $rows += [pscustomobject][ordered]@{
        Id = $id
        CSName = $csName
        Desc = $desc
        AssetName = $assetName
        DescriptorAssetName = $descriptorAssetName
        UIGroupName = $groupName
        AllowMultiInstance = $allowMulti
        PauseCoveredUIForm = $pauseCovered
        PackageName = $packageName
        ComponentName = $componentName
        ComponentType = $componentType
        FullScreen = $fullScreen
    }
}

if ($rows.Count -eq 0) {
    throw "UI config must declare at least one UI entry: $configFull"
}

$rows = @($rows | Sort-Object -Property Id)

$formConfig = [System.Text.StringBuilder]::new()
$null = $formConfig.AppendLine('// <auto-generated>')
$null = $formConfig.AppendLine('//     Generated by Tools/FairyGUI/Generate-FairyUIFormConfig.ps1 from Design/FairyGUI/ui_config.json.')
$null = $formConfig.AppendLine('//     Do not edit this file manually; update the JSON source and rerun the generator.')
$null = $formConfig.AppendLine('// </auto-generated>')
$null = $formConfig.AppendLine('using System.Collections.Generic;')
$null = $formConfig.AppendLine('')
$null = $formConfig.AppendLine('namespace Game')
$null = $formConfig.AppendLine('{')
$null = $formConfig.AppendLine('    public sealed class FairyUIFormConfig')
$null = $formConfig.AppendLine('    {')
$null = $formConfig.AppendLine('        public int Id { get; }')
$null = $formConfig.AppendLine('        public string CSName { get; }')
$null = $formConfig.AppendLine('        public string Desc { get; }')
$null = $formConfig.AppendLine('        public string AssetName { get; }')
$null = $formConfig.AppendLine('        public string DescriptorAssetName { get; }')
$null = $formConfig.AppendLine('        public string UIGroupName { get; }')
$null = $formConfig.AppendLine('        public bool AllowMultiInstance { get; }')
$null = $formConfig.AppendLine('        public bool PauseCoveredUIForm { get; }')
$null = $formConfig.AppendLine('        public string PackageName { get; }')
$null = $formConfig.AppendLine('        public string ComponentName { get; }')
$null = $formConfig.AppendLine('        public bool FullScreen { get; }')
$null = $formConfig.AppendLine('')
$null = $formConfig.AppendLine('        public FairyUIFormConfig(int id, string csName, string desc, string assetName, string descriptorAssetName, string uiGroupName, bool allowMultiInstance, bool pauseCoveredUIForm, string packageName, string componentName, bool fullScreen)')
$null = $formConfig.AppendLine('        {')
$null = $formConfig.AppendLine('            Id = id;')
$null = $formConfig.AppendLine('            CSName = csName;')
$null = $formConfig.AppendLine('            Desc = desc;')
$null = $formConfig.AppendLine('            AssetName = assetName;')
$null = $formConfig.AppendLine('            DescriptorAssetName = descriptorAssetName;')
$null = $formConfig.AppendLine('            UIGroupName = uiGroupName;')
$null = $formConfig.AppendLine('            AllowMultiInstance = allowMultiInstance;')
$null = $formConfig.AppendLine('            PauseCoveredUIForm = pauseCoveredUIForm;')
$null = $formConfig.AppendLine('            PackageName = packageName;')
$null = $formConfig.AppendLine('            ComponentName = componentName;')
$null = $formConfig.AppendLine('            FullScreen = fullScreen;')
$null = $formConfig.AppendLine('        }')
$null = $formConfig.AppendLine('    }')
$null = $formConfig.AppendLine('')
$null = $formConfig.AppendLine('    public static class FairyUIFormConfigRegistry')
$null = $formConfig.AppendLine('    {')
$null = $formConfig.AppendLine('        private static readonly Dictionary<int, FairyUIFormConfig> s_Configs = new Dictionary<int, FairyUIFormConfig>')
$null = $formConfig.AppendLine('        {')
foreach ($row in $rows) {
    $entry = '            { ' + $row.Id + ', new FairyUIFormConfig(' +
        $row.Id + ', ' +
        (ConvertTo-CSharpLiteral $row.CSName) + ', ' +
        (ConvertTo-CSharpLiteral $row.Desc) + ', ' +
        (ConvertTo-CSharpLiteral $row.AssetName) + ', ' +
        (ConvertTo-CSharpLiteral $row.DescriptorAssetName) + ', ' +
        (ConvertTo-CSharpLiteral $row.UIGroupName) + ', ' +
        $row.AllowMultiInstance.ToString().ToLowerInvariant() + ', ' +
        $row.PauseCoveredUIForm.ToString().ToLowerInvariant() + ', ' +
        (ConvertTo-CSharpLiteral $row.PackageName) + ', ' +
        (ConvertTo-CSharpLiteral $row.ComponentName) + ', ' +
        $row.FullScreen.ToString().ToLowerInvariant() + ') },'
    $null = $formConfig.AppendLine($entry)
}
$null = $formConfig.AppendLine('        };')
$null = $formConfig.AppendLine('')
$null = $formConfig.AppendLine('        public static FairyUIFormConfig GetOrDefault(int id)')
$null = $formConfig.AppendLine('        {')
$null = $formConfig.AppendLine('            s_Configs.TryGetValue(id, out FairyUIFormConfig config);')
$null = $formConfig.AppendLine('            return config;')
$null = $formConfig.AppendLine('        }')
$null = $formConfig.AppendLine('    }')
$null = $formConfig.AppendLine('}')

$uiIds = [System.Text.StringBuilder]::new()
$null = $uiIds.AppendLine('// <auto-generated>')
$null = $uiIds.AppendLine('//     Generated by Tools/FairyGUI/Generate-FairyUIFormConfig.ps1 from Design/FairyGUI/ui_config.json.')
$null = $uiIds.AppendLine('//     Do not edit this file manually; update the JSON source and rerun the generator.')
$null = $uiIds.AppendLine('// </auto-generated>')
$null = $uiIds.AppendLine('namespace ET.Client')
$null = $uiIds.AppendLine('{')
$null = $uiIds.AppendLine('    /// <summary>')
$null = $uiIds.AppendLine('    /// 界面编号')
$null = $uiIds.AppendLine('    /// </summary>')
$null = $uiIds.AppendLine('    public static class UGFUIFormId')
$null = $uiIds.AppendLine('    {')
$null = $uiIds.AppendLine('        public const int Undefined = 0;')
foreach ($row in $rows) {
    $null = $uiIds.AppendLine('')
    $null = $uiIds.AppendLine('        /// <summary>')
    $null = $uiIds.AppendLine('        /// ' + (ConvertTo-XmlText $row.Desc))
    $null = $uiIds.AppendLine('        /// </summary>')
    $null = $uiIds.AppendLine('        public const int ' + $row.CSName + ' = ' + $row.Id + ';')
}
$null = $uiIds.AppendLine('    }')
$null = $uiIds.AppendLine('}')

$componentRegistry = [System.Text.StringBuilder]::new()
$null = $componentRegistry.AppendLine('// <auto-generated>')
$null = $componentRegistry.AppendLine('//     Generated by Tools/FairyGUI/Generate-FairyUIFormConfig.ps1 from Design/FairyGUI/ui_config.json.')
$null = $componentRegistry.AppendLine('//     Do not edit this file manually; update the JSON source and rerun the generator.')
$null = $componentRegistry.AppendLine('// </auto-generated>')
$null = $componentRegistry.AppendLine('namespace ET.Client')
$null = $componentRegistry.AppendLine('{')
$null = $componentRegistry.AppendLine('    /// <summary>')
$null = $componentRegistry.AppendLine('    /// UI ID 到 ET Component 工厂的登记入口。每个 ComponentType 必须真实存在，否则编译失败。')
$null = $componentRegistry.AppendLine('    /// </summary>')
$null = $componentRegistry.AppendLine('    public static class FairyUIFormComponentRegistryGenerated')
$null = $componentRegistry.AppendLine('    {')
$null = $componentRegistry.AppendLine('        public static void RegisterAll()')
$null = $componentRegistry.AppendLine('        {')
foreach ($row in $rows) {
    $null = $componentRegistry.AppendLine('            FairyUIFormComponentRegistry.Register(UGFUIFormId.' + $row.CSName + ', static owner => owner.AddChild<' + $row.ComponentType + '>());')
}
$null = $componentRegistry.AppendLine('        }')
$null = $componentRegistry.AppendLine('    }')
$null = $componentRegistry.AppendLine('}')

$outputs = @(
    [pscustomobject]@{ Path = [System.IO.Path]::GetFullPath($FormConfigPath); Text = Get-NormalizedText $formConfig.ToString() },
    [pscustomobject]@{ Path = [System.IO.Path]::GetFullPath($UiIdPath); Text = Get-NormalizedText $uiIds.ToString() },
    [pscustomobject]@{ Path = [System.IO.Path]::GetFullPath($ComponentRegistryPath); Text = Get-NormalizedText $componentRegistry.ToString() }
)

$written = 0
foreach ($output in $outputs) {
    $bytes = $utf8NoBom.GetBytes($output.Text)
    if ($Check) {
        if (-not (Test-Path -LiteralPath $output.Path -PathType Leaf)) {
            throw "Generated file is missing: $($output.Path)"
        }
        $actual = [System.IO.File]::ReadAllBytes($output.Path)
        if ([System.Convert]::ToBase64String($actual) -cne [System.Convert]::ToBase64String($bytes)) {
            throw "Generated file is stale: $($output.Path). Run Tools/FairyGUI/Generate-FairyUIFormConfig.ps1."
        }
        continue
    }
    [System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($output.Path)) | Out-Null
    [System.IO.File]::WriteAllBytes($output.Path, $bytes)
    $written++
}

[pscustomobject][ordered]@{
    success = $true
    count = $rows.Count
    written = $written
    checked = [bool]$Check
    outputs = @($outputs | ForEach-Object { $_.Path })
} | ConvertTo-Json -Depth 10
