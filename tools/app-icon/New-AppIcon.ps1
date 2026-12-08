# Generates src/Zero.ConfigManager.App/Assets/app.ico (16-256 px, PNG entries) from the gear + Z geometry in
# src/Zero.ConfigManager.App/Assets/app-icon.svg (128-unit space). Keep both in sync when changing the icon.
# Usage: powershell -NoProfile -File tools/app-icon/New-AppIcon.ps1 [-PreviewDir <dir>]
param([string]$PreviewDir)

Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'

$root = Split-Path -Parent (Split-Path -Parent $PSScriptRoot)
$out = Join-Path $root 'src/Zero.ConfigManager.App/Assets/app.ico'
$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256

function New-RoundRectPath([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $p
}

function New-IconPng([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $g.ScaleTransform($size / 128.0, $size / 128.0)

    $bg = [System.Drawing.ColorTranslator]::FromHtml('#101216')
    $border = [System.Drawing.ColorTranslator]::FromHtml('#2A3240')
    $accent = [System.Drawing.ColorTranslator]::FromHtml('#3D8BFF')

    # Tile
    $tile = New-RoundRectPath 4 4 120 120 28
    $g.FillPath((New-Object System.Drawing.SolidBrush $bg), $tile)
    $g.DrawPath((New-Object System.Drawing.Pen $border, 4), $tile)

    # Gear: 8 teeth + body, centred at (64, 64)
    $accentBrush = New-Object System.Drawing.SolidBrush $accent
    $state = $g.Save()
    $g.TranslateTransform(64, 64)
    for ($i = 0; $i -lt 8; $i++) {
        $tooth = New-RoundRectPath -9 -46 18 16 3
        $g.FillPath($accentBrush, $tooth)
        $g.RotateTransform(45)
    }
    $g.FillEllipse($accentBrush, -34, -34, 68, 68)
    $g.Restore($state)

    # Z
    $z = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new(48, 46), [System.Drawing.PointF]::new(80, 46), [System.Drawing.PointF]::new(80, 55),
        [System.Drawing.PointF]::new(60, 73), [System.Drawing.PointF]::new(80, 73), [System.Drawing.PointF]::new(80, 82),
        [System.Drawing.PointF]::new(47, 82), [System.Drawing.PointF]::new(47, 73), [System.Drawing.PointF]::new(67, 55),
        [System.Drawing.PointF]::new(48, 55))
    $g.FillPolygon([System.Drawing.Brushes]::White, $z)

    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($PreviewDir) { $bmp.Save((Join-Path $PreviewDir "icon-$size.png"), [System.Drawing.Imaging.ImageFormat]::Png) }
    $bmp.Dispose()
    , $ms.ToArray()
}

if ($PreviewDir) { New-Item -ItemType Directory -Force $PreviewDir | Out-Null }
$images = foreach ($s in $sizes) { , (New-IconPng $s) }

# ICO container: ICONDIR + one ICONDIRENTRY per size, PNG payloads (supported since Windows Vista).
$fs = [System.IO.File]::Create($out)
$w = New-Object System.IO.BinaryWriter $fs
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$images[$i].Length); $w.Write([uint32]$offset)
    $offset += $images[$i].Length
}
foreach ($img in $images) { $w.Write($img) }
$w.Dispose()
Write-Output "Wrote $out ($((Get-Item $out).Length) bytes, sizes: $($sizes -join ', '))"
