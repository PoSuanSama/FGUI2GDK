[CmdletBinding()]
param(
    [Parameter(Mandatory)][string]$BaselineDir,
    [Parameter(Mandatory)][string]$CurrentDir,
    [string]$OutputPath,
    [ValidateRange(0, 255)][int]$ChannelTolerance = 24,
    [ValidateRange(0.0, 1.0)][double]$MaxChangedRatio = 0.002,
    [ValidateRange(0.0, 1.0)][double]$IgnoreTopLeftWidthRatio = 0.2,
    [ValidateRange(0.0, 1.0)][double]$IgnoreTopLeftHeightRatio = 0.2,
    [switch]$NoDiffImages
)

$ErrorActionPreference = 'Stop'
$utf8NoBom = [System.Text.UTF8Encoding]::new($false)

$baselineRoot = [System.IO.Path]::GetFullPath($BaselineDir)
$currentRoot = [System.IO.Path]::GetFullPath($CurrentDir)
if (-not (Test-Path -LiteralPath $baselineRoot -PathType Container)) {
    throw "Audit baseline directory does not exist: $baselineRoot"
}
if (-not (Test-Path -LiteralPath $currentRoot -PathType Container)) {
    throw "Audit current directory does not exist: $currentRoot"
}
if ([string]::IsNullOrWhiteSpace($OutputPath)) {
    $OutputPath = Join-Path $currentRoot 'audit-diff-report.json'
}
$OutputPath = [System.IO.Path]::GetFullPath($OutputPath)
$outputDirectory = [System.IO.Path]::GetDirectoryName($OutputPath)
[System.IO.Directory]::CreateDirectory($outputDirectory) | Out-Null
$diffDirectory = Join-Path $outputDirectory 'diff'
if (-not $NoDiffImages) {
    [System.IO.Directory]::CreateDirectory($diffDirectory) | Out-Null
}

Add-Type -AssemblyName System.Drawing
if (-not ('FairyVisualDiffTool' -as [type])) {
    $drawingAssemblyPath = [System.Drawing.Bitmap].Assembly.Location
    $drawingDirectory = [System.IO.Path]::GetDirectoryName($drawingAssemblyPath)
    $drawingReferences = @($drawingAssemblyPath)
    foreach ($dependency in @('System.Drawing.Primitives.dll', 'System.Drawing.dll', 'System.Private.Windows.Core.dll', 'System.Private.Windows.GdiPlus.dll')) {
        foreach ($dependencyDirectory in @($drawingDirectory, (Join-Path $drawingDirectory 'ref'))) {
            $dependencyPath = Join-Path $dependencyDirectory $dependency
            if ((Test-Path -LiteralPath $dependencyPath -PathType Leaf) -and ($drawingReferences -notcontains $dependencyPath)) {
                $drawingReferences += $dependencyPath
                break
            }
        }
    }
    Add-Type -ReferencedAssemblies $drawingReferences -TypeDefinition @'
using System;
using System.Drawing;
using System.Drawing.Imaging;
using System.Runtime.InteropServices;

public sealed class FairyPixelDiffResult
{
    public int Width;
    public int Height;
    public long ComparedPixels;
    public long IgnoredPixels;
    public long ChangedPixels;
    public double ChangedRatio;
    public double MeanAbsDiff;
    public int MaxChannelDiff;
}

public static class FairyVisualDiffTool
{
    public static FairyPixelDiffResult Compare(
        string baselinePath,
        string currentPath,
        string diffPath,
        double ignoreWidthRatio,
        double ignoreHeightRatio,
        int tolerance)
    {
        using (Bitmap baseline = new Bitmap(baselinePath))
        using (Bitmap current = new Bitmap(currentPath))
        {
            if (baseline.Width != current.Width || baseline.Height != current.Height)
            {
                throw new InvalidOperationException(
                    "Image size mismatch: baseline " + baseline.Width + "x" + baseline.Height +
                    ", current " + current.Width + "x" + current.Height + ".");
            }
            int width = baseline.Width;
            int height = baseline.Height;
            int ignoreWidth = (int)Math.Floor(width * ignoreWidthRatio);
            int ignoreHeight = (int)Math.Floor(height * ignoreHeightRatio);
            using (Bitmap left = ToRgb24(baseline))
            using (Bitmap right = ToRgb24(current))
            using (Bitmap diff = diffPath == null ? null : new Bitmap(width, height, PixelFormat.Format24bppRgb))
            {
                Rectangle rect = new Rectangle(0, 0, width, height);
                BitmapData leftData = left.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                BitmapData rightData = right.LockBits(rect, ImageLockMode.ReadOnly, PixelFormat.Format24bppRgb);
                BitmapData diffData = diff == null ? null : diff.LockBits(rect, ImageLockMode.WriteOnly, PixelFormat.Format24bppRgb);
                FairyPixelDiffResult result;
                try
                {
                    int stride = leftData.Stride;
                    byte[] leftBytes = new byte[stride * height];
                    byte[] rightBytes = new byte[stride * height];
                    Marshal.Copy(leftData.Scan0, leftBytes, 0, leftBytes.Length);
                    Marshal.Copy(rightData.Scan0, rightBytes, 0, rightBytes.Length);
                    byte[] diffBytes = diffData == null ? null : new byte[stride * height];
                    long compared = 0;
                    long ignored = 0;
                    long changed = 0;
                    long sumAbs = 0;
                    int maxChannelDiff = 0;
                    for (int y = 0; y < height; y++)
                    {
                        int row = y * stride;
                        for (int x = 0; x < width; x++)
                        {
                            int i = row + x * 3;
                            if (x < ignoreWidth && y < ignoreHeight)
                            {
                                ignored++;
                                if (diffBytes != null)
                                {
                                    diffBytes[i] = 48;
                                    diffBytes[i + 1] = 48;
                                    diffBytes[i + 2] = 48;
                                }
                                continue;
                            }
                            int db = Math.Abs(leftBytes[i] - rightBytes[i]);
                            int dg = Math.Abs(leftBytes[i + 1] - rightBytes[i + 1]);
                            int dr = Math.Abs(leftBytes[i + 2] - rightBytes[i + 2]);
                            int max = Math.Max(db, Math.Max(dg, dr));
                            sumAbs += db + dg + dr;
                            if (max > maxChannelDiff) maxChannelDiff = max;
                            compared++;
                            if (max > tolerance)
                            {
                                changed++;
                                if (diffBytes != null)
                                {
                                    diffBytes[i] = 255;
                                    diffBytes[i + 1] = 0;
                                    diffBytes[i + 2] = 255;
                                }
                            }
                            else if (diffBytes != null)
                            {
                                // Keep unchanged areas visible as a dim grayscale reference.
                                byte dim = (byte)(rightBytes[i] / 4);
                                diffBytes[i] = dim;
                                diffBytes[i + 1] = dim;
                                diffBytes[i + 2] = dim;
                            }
                        }
                    }
                    if (diffBytes != null)
                    {
                        Marshal.Copy(diffBytes, 0, diffData.Scan0, diffBytes.Length);
                    }
                    result = new FairyPixelDiffResult
                    {
                        Width = width,
                        Height = height,
                        ComparedPixels = compared,
                        IgnoredPixels = ignored,
                        ChangedPixels = changed,
                        ChangedRatio = compared == 0 ? 0.0 : (double)changed / compared,
                        MeanAbsDiff = compared == 0 ? 0.0 : (double)sumAbs / (compared * 3.0),
                        MaxChannelDiff = maxChannelDiff
                    };
                }
                finally
                {
                    if (diffData != null) diff.UnlockBits(diffData);
                    right.UnlockBits(rightData);
                    left.UnlockBits(leftData);
                }
                if (diff != null)
                {
                    diff.Save(diffPath, ImageFormat.Png);
                }
                return result;
            }
        }
    }

    private static Bitmap ToRgb24(Bitmap source)
    {
        Bitmap copy = new Bitmap(source.Width, source.Height, PixelFormat.Format24bppRgb);
        using (Graphics graphics = Graphics.FromImage(copy))
        {
            graphics.DrawImageUnscaled(source, 0, 0);
        }
        return copy;
    }
}
'@
}

function Get-AuditFiles {
    param([Parameter(Mandatory)][string]$Root)
    $files = @{}
    foreach ($pattern in @('visual-*.jpg', 'visual-*.png', 'layout-*.json')) {
        foreach ($file in @(Get-ChildItem -LiteralPath $Root -File -Filter $pattern)) {
            $files[$file.Name] = $file.FullName
        }
    }
    return $files
}

$baselineFiles = Get-AuditFiles $baselineRoot
$currentFiles = Get-AuditFiles $currentRoot
if ($baselineFiles.Count -eq 0) {
    throw "Audit baseline has no visual-* or layout-* artifacts: $baselineRoot"
}

$failures = New-Object System.Collections.Generic.List[string]
$visualResults = New-Object System.Collections.Generic.List[object]
$layoutResults = New-Object System.Collections.Generic.List[object]

foreach ($name in @($baselineFiles.Keys | Sort-Object)) {
    if (-not $currentFiles.ContainsKey($name)) {
        $failures.Add("Missing current artifact: $name")
    }
}
foreach ($name in @($currentFiles.Keys | Sort-Object)) {
    if (-not $baselineFiles.ContainsKey($name)) {
        $failures.Add("Unexpected current artifact not present in baseline: $name")
    }
}

foreach ($name in @($baselineFiles.Keys | Sort-Object)) {
    if (-not $currentFiles.ContainsKey($name)) { continue; }
    $baselinePath = $baselineFiles[$name]
    $currentPath = $currentFiles[$name]
    if ($name.EndsWith('.json', [System.StringComparison]::OrdinalIgnoreCase)) {
        $baselineJson = Get-Content -Raw -LiteralPath $baselinePath | ConvertFrom-Json
        $currentJson = Get-Content -Raw -LiteralPath $currentPath | ConvertFrom-Json
        foreach ($json in @($baselineJson, $currentJson)) {
            if ($null -ne $json.PSObject.Properties['generatedAtUtc']) {
                $json.generatedAtUtc = '<ignored>'
            }
        }
        $baselineCanonical = $baselineJson | ConvertTo-Json -Depth 100 -Compress
        $currentCanonical = $currentJson | ConvertTo-Json -Depth 100 -Compress
        $equal = $baselineCanonical -ceq $currentCanonical
        if (-not $equal) {
            $failures.Add("Layout report changed: $name")
        }
        $layoutResults.Add([pscustomobject][ordered]@{
            name = $name
            equal = $equal
        })
        continue
    }

    $diffPath = $null
    if (-not $NoDiffImages) {
        $diffPath = Join-Path $diffDirectory ("diff-" + [System.IO.Path]::GetFileNameWithoutExtension($name) + '.png')
    }
    try {
        $stats = [FairyVisualDiffTool]::Compare(
            $baselinePath,
            $currentPath,
            $diffPath,
            $IgnoreTopLeftWidthRatio,
            $IgnoreTopLeftHeightRatio,
            $ChannelTolerance)
    }
    catch {
        $failures.Add("Visual comparison failed for ${name}: $($_.Exception.Message)")
        $visualResults.Add([pscustomobject][ordered]@{
            name = $name
            passed = $false
            error = $_.Exception.Message
        })
        continue
    }

    $passed = $stats.ChangedRatio -le $MaxChangedRatio
    if (-not $passed) {
        $failures.Add(("Visual change exceeded threshold for {0}: {1:P4} > {2:P4}." -f $name, $stats.ChangedRatio, $MaxChangedRatio))
    }
    $visualResults.Add([pscustomobject][ordered]@{
        name = $name
        passed = $passed
        width = $stats.Width
        height = $stats.Height
        comparedPixels = $stats.ComparedPixels
        ignoredPixels = $stats.IgnoredPixels
        changedPixels = $stats.ChangedPixels
        changedRatio = [Math]::Round($stats.ChangedRatio, 8)
        meanAbsDiff = [Math]::Round($stats.MeanAbsDiff, 4)
        maxChannelDiff = $stats.MaxChannelDiff
        diffImage = if ($null -eq $diffPath) { $null } else { $diffPath }
    })
}

$report = [pscustomobject][ordered]@{
    generatedAtUtc = [DateTime]::UtcNow.ToString('o')
    success = $failures.Count -eq 0
    baselineDir = $baselineRoot
    currentDir = $currentRoot
    parameters = [ordered]@{
        channelTolerance = $ChannelTolerance
        maxChangedRatio = $MaxChangedRatio
        ignoreTopLeftWidthRatio = $IgnoreTopLeftWidthRatio
        ignoreTopLeftHeightRatio = $IgnoreTopLeftHeightRatio
    }
    visual = $visualResults.ToArray()
    layouts = $layoutResults.ToArray()
    failures = $failures.ToArray()
}
[System.IO.File]::WriteAllText($OutputPath, ($report | ConvertTo-Json -Depth 20), $utf8NoBom)
$report | ConvertTo-Json -Depth 20 -Compress
if (-not $report.success) { exit 1 }
