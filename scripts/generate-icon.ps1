param(
    [string]$SourcePng = ""
)

$ErrorActionPreference = "Stop"
Set-StrictMode -Version Latest

Add-Type -AssemblyName System.Drawing

$RepoRoot = (Resolve-Path (Join-Path $PSScriptRoot "..")).Path
if ([string]::IsNullOrWhiteSpace($SourcePng)) {
    $SourcePng = Join-Path $RepoRoot "assets\app-icon.png"
}

if (-not (Test-Path $SourcePng)) {
    throw "Source icon PNG not found: $SourcePng"
}

$TargetIco = Join-Path $RepoRoot "assets\app-icon.ico"
$WwwRootDir = Join-Path $RepoRoot "src\VirtualFTP.Management.Api\wwwroot"
$DesktopAssetsDir = Join-Path $RepoRoot "src\VirtualFTP.Desktop\Assets"

New-Item -ItemType Directory -Force -Path $WwwRootDir | Out-Null
New-Item -ItemType Directory -Force -Path $DesktopAssetsDir | Out-Null

function New-ResizedPngBytes {
    param(
        [System.Drawing.Image]$SourceImage,
        [int]$Size
    )

    $bmp = New-Object System.Drawing.Bitmap($Size, $Size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $bmp.SetResolution(96, 96)
        $g = [System.Drawing.Graphics]::FromImage($bmp)
        try {
            $g.Clear([System.Drawing.Color]::Transparent)
            $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
            $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
            $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality

            $destRect = New-Object System.Drawing.Rectangle(0, 0, $Size, $Size)
            $g.DrawImage($SourceImage, $destRect, 0, 0, $SourceImage.Width, $SourceImage.Height, [System.Drawing.GraphicsUnit]::Pixel)
        } finally {
            $g.Dispose()
        }

        $ms = New-Object System.IO.MemoryStream
        try {
            $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
            return $ms.ToArray()
        } finally {
            $ms.Dispose()
        }
    } finally {
        $bmp.Dispose()
    }
}

$sizes = @(16, 32, 48, 64, 128, 256)
$frames = New-Object System.Collections.Generic.List[object]

$sourceImage = [System.Drawing.Image]::FromFile((Resolve-Path $SourcePng).Path)
try {
    Write-Host ("Source icon: {0} ({1}x{2})" -f $SourcePng, $sourceImage.Width, $sourceImage.Height) -ForegroundColor Cyan
    foreach ($sz in $sizes) {
        $pngBytes = New-ResizedPngBytes -SourceImage $sourceImage -Size $sz
        $frames.Add([PSCustomObject]@{ Size = $sz; Bytes = $pngBytes })
    }
} finally {
    $sourceImage.Dispose()
}

# Build PNG-compressed multi-size ICO (Vista+ / Windows 10/11 / Avalonia / Browser compatible)
$icoStream = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($icoStream)
try {
    # ICONDIR header (6 bytes)
    $bw.Write([UInt16]0)                # Reserved
    $bw.Write([UInt16]1)                # Type: 1 = ICO
    $bw.Write([UInt16]$frames.Count)    # Count

    $offset = 6 + (16 * $frames.Count)
    foreach ($f in $frames) {
        $dimByte = if ($f.Size -ge 256) { [byte]0 } else { [byte]$f.Size }
        $bw.Write($dimByte)                     # Width (0 means 256)
        $bw.Write($dimByte)                     # Height (0 means 256)
        $bw.Write([byte]0)                      # ColorCount
        $bw.Write([byte]0)                      # Reserved
        $bw.Write([UInt16]1)                    # Planes
        $bw.Write([UInt16]32)                   # BitCount
        $bw.Write([UInt32]$f.Bytes.Length)      # BytesInRes
        $bw.Write([UInt32]$offset)              # ImageOffset
        $offset += $f.Bytes.Length
    }

    foreach ($f in $frames) {
        $bw.Write([byte[]]$f.Bytes)
    }

    $bw.Flush()
    [System.IO.File]::WriteAllBytes($TargetIco, $icoStream.ToArray())
} finally {
    $bw.Dispose()
    $icoStream.Dispose()
}

$uiPng256 = ($frames | Where-Object { $_.Size -eq 256 } | Select-Object -First 1).Bytes

Copy-Item -Force $TargetIco (Join-Path $WwwRootDir "favicon.ico")
[System.IO.File]::WriteAllBytes((Join-Path $WwwRootDir "app-icon.png"), $uiPng256)

Copy-Item -Force $TargetIco (Join-Path $DesktopAssetsDir "app-icon.ico")
[System.IO.File]::WriteAllBytes((Join-Path $DesktopAssetsDir "app-icon.png"), $uiPng256)

Write-Host ("Generated {0} ({1} bytes, {2} sizes: {3})" -f $TargetIco, (Get-Item $TargetIco).Length, $frames.Count, ($sizes -join ", ")) -ForegroundColor Green
Write-Host ("Updated Web UI icons: {0}, {1}" -f (Join-Path $WwwRootDir "favicon.ico"), (Join-Path $WwwRootDir "app-icon.png")) -ForegroundColor Green
Write-Host ("Updated Desktop icons: {0}, {1}" -f (Join-Path $DesktopAssetsDir "app-icon.ico"), (Join-Path $DesktopAssetsDir "app-icon.png")) -ForegroundColor Green

