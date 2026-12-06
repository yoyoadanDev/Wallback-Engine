#requires -Version 5.1
# Draws the Wallback mark (a graphite postcard: moon over two ridges) and packs
# it into a multi-resolution .ico used by the app, the window and the tray.
Add-Type -AssemblyName System.Drawing

$outDir = Join-Path $PSScriptRoot '..\assets'
$outDir = [System.IO.Path]::GetFullPath($outDir)
New-Item -ItemType Directory -Force $outDir | Out-Null
$outFile = Join-Path $outDir 'wallback.ico'

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function New-MarkBitmap([int]$size, [switch]$Bare) {
    $bmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $s = $size / 256.0
    $ink = [System.Drawing.Color]::FromArgb(231, 220, 198)
    $amber = [System.Drawing.Color]::FromArgb(217, 164, 65)
    $paper = [System.Drawing.Color]::FromArgb(27, 23, 18)
    $edge = [System.Drawing.Color]::FromArgb(90, 231, 220, 198)
    $halo = [System.Drawing.Color]::FromArgb(165, 18, 15, 12)

    # Small sizes drop the card so the mark stays legible on a dark taskbar.
    if (-not $Bare) {
        $card = New-RoundedPath (10 * $s) (10 * $s) (236 * $s) (236 * $s) (34 * $s)
        $bg = New-Object System.Drawing.SolidBrush($paper)
        $g.FillPath($bg, $card)
        $penEdge = New-Object System.Drawing.Pen($edge, [Math]::Max(1.0, 2.2 * $s))
        $g.DrawPath($penEdge, $card)
        $card.Dispose()
    }

    # Moon
    if ($Bare) {
        $haloBrush = New-Object System.Drawing.SolidBrush($halo)
        $g.FillEllipse($haloBrush, 147 * $s, 47 * $s, 64 * $s, 64 * $s)
        $haloBrush.Dispose()
    }
    $moonBrush = New-Object System.Drawing.SolidBrush($amber)
    $moonSize = 54 * $s
    $g.FillEllipse($moonBrush, 152 * $s, 52 * $s, $moonSize, $moonSize)
    $moonBrush.Dispose()

    # Ridges (two passes give a pencil double-stroke)
    $inkPen = New-Object System.Drawing.Pen($ink, [Math]::Max(1.0, 11 * $s))
    $inkPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $inkPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $inkPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $ridgeA = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new([float](38 * $s), [float](196 * $s)),
        [System.Drawing.PointF]::new([float](92 * $s), [float](118 * $s)),
        [System.Drawing.PointF]::new([float](132 * $s), [float](168 * $s)),
        [System.Drawing.PointF]::new([float](172 * $s), [float](126 * $s)),
        [System.Drawing.PointF]::new([float](218 * $s), [float](196 * $s))
    )
    if ($Bare) {
        $haloPen = New-Object System.Drawing.Pen($halo, [Math]::Max(2.0, 15 * $s))
        $haloPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
        $haloPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
        $haloPen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
        $g.DrawLines($haloPen, $ridgeA)
        $haloPen.Dispose()
    }
    $g.DrawLines($inkPen, $ridgeA)

    $faintPen = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(120, 231, 220, 198), [Math]::Max(1.0, 5 * $s))
    $faintPen.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $faintPen.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $ridgeB = [System.Drawing.PointF[]]@(
        [System.Drawing.PointF]::new([float](52 * $s), [float](196 * $s)),
        [System.Drawing.PointF]::new([float](96 * $s), [float](142 * $s)),
        [System.Drawing.PointF]::new([float](126 * $s), [float](178 * $s)),
        [System.Drawing.PointF]::new([float](166 * $s), [float](138 * $s)),
        [System.Drawing.PointF]::new([float](202 * $s), [float](196 * $s))
    )
    $g.DrawLines($faintPen, $ridgeB)

    # Ground line
    $groundPen = New-Object System.Drawing.Pen($amber, [Math]::Max(1.0, 4 * $s))
    $g.DrawLine($groundPen, 38 * $s, 214 * $s, 218 * $s, 214 * $s)

    $g.Dispose()
    return $bmp
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$payloads = @()
foreach ($size in $sizes) {
    $bmp = if ($size -le 32) { New-MarkBitmap $size -Bare } else { New-MarkBitmap $size }
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $payloads += ,@{ Size = $size; Bytes = $ms.ToArray() }
    if ($size -eq 32) {
        $bmp.Save((Join-Path $outDir 'wallback-32.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    if ($size -eq 256) {
        $bmp.Save((Join-Path $outDir 'wallback-256.png'), [System.Drawing.Imaging.ImageFormat]::Png)
    }
    $ms.Dispose()
    $bmp.Dispose()
}

$fs = [System.IO.File]::Create($outFile)
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([UInt16]0)          # reserved
$bw.Write([UInt16]1)          # type: icon
$bw.Write([UInt16]$payloads.Count)
$offset = 6 + (16 * $payloads.Count)
foreach ($p in $payloads) {
    $dim = if ($p.Size -ge 256) { 0 } else { $p.Size }
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]$dim)
    $bw.Write([Byte]0)
    $bw.Write([Byte]0)
    $bw.Write([UInt16]1)
    $bw.Write([UInt16]32)
    $bw.Write([UInt32]$p.Bytes.Length)
    $bw.Write([UInt32]$offset)
    $offset += $p.Bytes.Length
}
foreach ($p in $payloads) { $bw.Write($p.Bytes) }
$bw.Flush()
$bw.Close()
$fs.Close()

# Keep the app's embedded resources in step with the generated art.
$appAssets = Join-Path $PSScriptRoot '..\src\Wallback.App\Assets'
$appAssets = [System.IO.Path]::GetFullPath($appAssets)
if (Test-Path $appAssets) {
    Copy-Item $outFile (Join-Path $appAssets 'wallback.ico') -Force
    Copy-Item (Join-Path $outDir 'wallback-32.png') (Join-Path $appAssets 'wallback-32.png') -Force
}

Write-Host "Wrote $outFile"
