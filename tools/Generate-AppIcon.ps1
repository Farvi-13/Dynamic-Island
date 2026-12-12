<#
.SYNOPSIS
    Regenerates src/DynamicIsland/Resources/AppIcon.ico (exe and tray icon).

.DESCRIPTION
    Draws a black rounded "pill" with a light 1 px outline (visible on both dark and light taskbars)
    and a white dot on its right, at several sizes, and packs them as PNG frames into one .ico.

    Run from anywhere:  powershell -ExecutionPolicy Bypass -File tools/Generate-AppIcon.ps1
#>
[CmdletBinding()]
param(
    [string]$OutFile
)

$ErrorActionPreference = 'Stop'

# Windows PowerShell 5.1 leaves $PSScriptRoot empty in parameter defaults, so resolve it here.
if (-not $OutFile) {
    $OutFile = Join-Path $PSScriptRoot '..\src\DynamicIsland\Resources\AppIcon.ico'
}
Add-Type -AssemblyName System.Drawing

$sizes = 16, 20, 24, 32, 48, 256

function New-IconFrame([int]$size) {
    $bitmap = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bitmap)
    try {
        $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
        $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
        $g.Clear([System.Drawing.Color]::Transparent)

        # Pill: full width, ~half the height, vertically centered.
        $stroke = [Math]::Max(1.0, $size / 32.0)
        $height = [Math]::Round($size * 0.5)
        $x = $stroke / 2
        $y = ($size - $height) / 2
        $w = $size - $stroke
        $h = $height
        $r = $h / 2

        $path = New-Object System.Drawing.Drawing2D.GraphicsPath
        $path.AddArc($x, $y, 2 * $r, $h, 90, 180)
        $path.AddArc($x + $w - 2 * $r, $y, 2 * $r, $h, 270, 180)
        $path.CloseFigure()

        $fill = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::FromArgb(255, 0, 0, 0))
        $pen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 200, 200, 200), $stroke)
        $g.FillPath($fill, $path)
        $g.DrawPath($pen, $path)

        # White dot near the right end of the pill.
        $dot = $h * 0.42
        $dotBrush = New-Object System.Drawing.SolidBrush([System.Drawing.Color]::White)
        $g.FillEllipse($dotBrush, $x + $w - $r - $dot / 2, $y + ($h - $dot) / 2, $dot, $dot)

        $fill.Dispose(); $pen.Dispose(); $dotBrush.Dispose(); $path.Dispose()
    }
    finally {
        $g.Dispose()
    }

    try {
        if ($size -ge 256) {
            # Large frame: PNG-compressed (standard since Vista).
            $stream = New-Object System.IO.MemoryStream
            $bitmap.Save($stream, [System.Drawing.Imaging.ImageFormat]::Png)
            return ,$stream.ToArray()
        }
        # Small frames: classic 32-bit DIB. Older loaders (System.Drawing.Icon, used for the tray icon)
        # cannot read PNG frames below 256 px.
        return ,(ConvertTo-Dib $bitmap)
    }
    finally {
        $bitmap.Dispose()
    }
}

# BITMAPINFOHEADER + bottom-up BGRA pixels + 1-bpp AND mask (all zero: alpha does the masking).
function ConvertTo-Dib([System.Drawing.Bitmap]$bitmap) {
    $size = $bitmap.Width
    $rect = New-Object System.Drawing.Rectangle(0, 0, $size, $size)
    $data = $bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    try {
        $stride = $data.Stride
        $pixels = New-Object byte[] ($stride * $size)
        [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $pixels, 0, $pixels.Length)
    }
    finally {
        $bitmap.UnlockBits($data)
    }

    $maskStride = [int]([Math]::Ceiling($size / 32.0) * 4)
    $stream = New-Object System.IO.MemoryStream
    $w = New-Object System.IO.BinaryWriter($stream)
    $w.Write([UInt32]40)            # biSize
    $w.Write([Int32]$size)          # biWidth
    $w.Write([Int32]($size * 2))    # biHeight: XOR image + AND mask
    $w.Write([UInt16]1)             # biPlanes
    $w.Write([UInt16]32)            # biBitCount
    $w.Write([UInt32]0)             # biCompression: BI_RGB
    $w.Write([UInt32]($size * $size * 4 + $maskStride * $size))
    $w.Write([Int32]0); $w.Write([Int32]0); $w.Write([UInt32]0); $w.Write([UInt32]0)

    for ($row = $size - 1; $row -ge 0; $row--) {   # bottom-up
        $w.Write($pixels, $row * $stride, $size * 4)
    }
    $w.Write((New-Object byte[] ($maskStride * $size)))
    $w.Flush()
    return ,$stream.ToArray()
}

$frames = foreach ($size in $sizes) { ,(New-IconFrame $size) }

# ICO container: ICONDIR, one ICONDIRENTRY per frame, then the PNG payloads.
$out = New-Object System.IO.MemoryStream
$writer = New-Object System.IO.BinaryWriter($out)
$writer.Write([UInt16]0)               # reserved
$writer.Write([UInt16]1)               # type: icon
$writer.Write([UInt16]$sizes.Count)

$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $size = $sizes[$i]
    $dim = if ($size -ge 256) { 0 } else { $size }   # 0 means 256
    $writer.Write([Byte]$dim)          # width
    $writer.Write([Byte]$dim)          # height
    $writer.Write([Byte]0)             # palette colors
    $writer.Write([Byte]0)             # reserved
    $writer.Write([UInt16]1)           # color planes
    $writer.Write([UInt16]32)          # bits per pixel
    $writer.Write([UInt32]$frames[$i].Length)
    $writer.Write([UInt32]$offset)
    $offset += $frames[$i].Length
}
foreach ($frame in $frames) { $writer.Write($frame) }
$writer.Flush()

$fullPath = [System.IO.Path]::GetFullPath($OutFile)
[System.IO.Directory]::CreateDirectory([System.IO.Path]::GetDirectoryName($fullPath)) | Out-Null
[System.IO.File]::WriteAllBytes($fullPath, $out.ToArray())
$writer.Dispose()

Write-Host "Wrote $fullPath ($($sizes -join ', ') px)"
