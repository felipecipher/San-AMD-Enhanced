param(
    [string]$OutIco = (Join-Path $PSScriptRoot "app.ico"),
    [string]$OutPreviewPng = (Join-Path $PSScriptRoot "app-icon-256.png")
)

$ErrorActionPreference = "Stop"

Add-Type -AssemblyName PresentationCore
Add-Type -AssemblyName PresentationFramework
Add-Type -AssemblyName WindowsBase
Add-Type -AssemblyName System.Drawing

function New-ColorFromHex([string]$hex, [byte]$alpha = 255) {
    $c = [System.Windows.Media.ColorConverter]::ConvertFromString($hex)
    return [System.Windows.Media.Color]::FromArgb($alpha, $c.R, $c.G, $c.B)
}

function New-SquircleGeometry([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
    $geo = New-Object System.Windows.Media.PathGeometry
    $fig = New-Object System.Windows.Media.PathFigure
    $fig.IsClosed = $true
    $fig.IsFilled = $true

    # Continuous superellipse-inspired cubic-Bezier corner handle (~0.55228 for circle, ~0.64 for squircle)
    $k = $r * 0.62
    $x0 = $x; $x1 = $x + $w
    $y0 = $y; $y1 = $y + $h

    $fig.StartPoint = New-Object System.Windows.Point(($x0 + $r), $y0)
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point(($x1 - $r), $y0)), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point(($x1 - $r + $k), $y0)),
        (New-Object System.Windows.Point($x1, ($y0 + $r - $k))),
        (New-Object System.Windows.Point($x1, ($y0 + $r))), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point($x1, ($y1 - $r))), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point($x1, ($y1 - $r + $k))),
        (New-Object System.Windows.Point(($x1 - $r + $k), $y1)),
        (New-Object System.Windows.Point(($x1 - $r), $y1)), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point(($x0 + $r), $y1)), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point(($x0 + $r - $k), $y1)),
        (New-Object System.Windows.Point($x0, ($y1 - $r + $k))),
        (New-Object System.Windows.Point($x0, ($y1 - $r))), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point($x0, ($y0 + $r))), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point($x0, ($y0 + $r - $k))),
        (New-Object System.Windows.Point(($x0 + $r - $k), $y0)),
        (New-Object System.Windows.Point(($x0 + $r), $y0)), $true)))

    $geo.Figures.Add($fig)
    $geo.Freeze()
    return $geo
}

function New-HalfPlaneClip([double]$cutYAt50, [double]$slope, [double]$gapHalf, [bool]$isUpper) {
    # Line: y(x) = cutYAt50 + slope * (x - 50) +/- gapHalf
    $offset = if ($isUpper) { -$gapHalf } else { $gapHalf }
    $yLeft  = $cutYAt50 + $slope * (-10.0 - 50.0) + $offset
    $yRight = $cutYAt50 + $slope * (110.0 - 50.0) + $offset
    $yOuter = if ($isUpper) { -20.0 } else { 120.0 }

    $geo = New-Object System.Windows.Media.PathGeometry
    $fig = New-Object System.Windows.Media.PathFigure
    $fig.IsClosed = $true
    $fig.IsFilled = $true
    $fig.StartPoint = New-Object System.Windows.Point(-10.0, $yLeft)
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point(110.0, $yRight)), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point(110.0, $yOuter)), $true)))
    $fig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point(-10.0, $yOuter)), $true)))
    $geo.Figures.Add($fig)
    $geo.Freeze()
    return $geo
}

function Render-IconFramePng([int]$size) {
    # Render at 4x supersampling in WPF, then downsample with HighQualityBicubic for razor-sharp edges
    $ss = 4
    $renderSize = $size * $ss
    $scale = $renderSize / 100.0

    # Pixel-snap outer breathing margin (~6%) cleanly at target resolution
    $marginTarget = [Math]::Max(1.0, [Math]::Round($size * 0.06))
    if ($size -eq 24) { $marginTarget = 1.5 }
    $marginNorm = ($marginTarget / $size) * 100.0
    $boxNorm = 100.0 - (2.0 * $marginNorm)
    $cornerNorm = $boxNorm * 0.22

    # Tune monogram boldness & precision cut gap for small sizes (16/24) vs large sizes
    if ($size -le 16) {
        $strokeWidth = 13.0
        $gapHalf = 2.4
        $rimPx = 1.0
    } elseif ($size -le 24) {
        $strokeWidth = 12.2
        $gapHalf = 2.1
        $rimPx = 1.0
    } elseif ($size -le 32) {
        $strokeWidth = 11.6
        $gapHalf = 1.85
        $rimPx = 1.0
    } elseif ($size -le 48) {
        $strokeWidth = 11.2
        $gapHalf = 1.65
        $rimPx = 1.1
    } elseif ($size -le 64) {
        $strokeWidth = 11.0
        $gapHalf = 1.6
        $rimPx = 1.25
    } else {
        $strokeWidth = 10.8
        $gapHalf = 1.55
        $rimPx = [Math]::Max(1.5, $size * 0.0075)
    }

    $rimNorm = ($rimPx / $size) * 100.0

    $squircleOuter = New-SquircleGeometry $marginNorm $marginNorm $boxNorm $boxNorm $cornerNorm
    $squircleRim   = New-SquircleGeometry ($marginNorm + $rimNorm * 0.5) ($marginNorm + $rimNorm * 0.5) ($boxNorm - $rimNorm) ($boxNorm - $rimNorm) ([Math]::Max(1.0, $cornerNorm - $rimNorm * 0.5))

    # Geometric S centerline (180-deg symmetric around 50,50 with generous inner loop radius)
    $centerline = New-Object System.Windows.Media.PathGeometry
    $sFig = New-Object System.Windows.Media.PathFigure
    $sFig.IsClosed = $false
    $sFig.StartPoint = New-Object System.Windows.Point(67.5, 29.5)
    $sFig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point(61.0, 23.5)),
        (New-Object System.Windows.Point(35.5, 23.0)),
        (New-Object System.Windows.Point(33.5, 35.0)), $true)))
    $sFig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point(32.5, 41.0)),
        (New-Object System.Windows.Point(37.0, 43.5)),
        (New-Object System.Windows.Point(44.0, 47.0)), $true)))
    $sFig.Segments.Add((New-Object System.Windows.Media.LineSegment((New-Object System.Windows.Point(56.0, 53.0)), $true)))
    $sFig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point(63.0, 56.5)),
        (New-Object System.Windows.Point(67.5, 59.0)),
        (New-Object System.Windows.Point(66.5, 65.0)), $true)))
    $sFig.Segments.Add((New-Object System.Windows.Media.BezierSegment(
        (New-Object System.Windows.Point(64.5, 77.0)),
        (New-Object System.Windows.Point(39.0, 76.5)),
        (New-Object System.Windows.Point(32.5, 70.5)), $true)))
    $centerline.Figures.Add($sFig)
    $centerline.Freeze()

    $widenPen = New-Object System.Windows.Media.Pen([System.Windows.Media.Brushes]::White, $strokeWidth)
    $widenPen.StartLineCap = [System.Windows.Media.PenLineCap]::Flat
    $widenPen.EndLineCap = [System.Windows.Media.PenLineCap]::Flat
    $widenPen.LineJoin = [System.Windows.Media.PenLineJoin]::Round
    $widenPen.Freeze()

    $sFull = $centerline.GetWidenedPathGeometry($widenPen, 0.01, [System.Windows.Media.ToleranceType]::Absolute)

    # Diagonal crimson precision slice across the lower-right spine/turn transition
    $cutYAt50 = 54.2
    $cutSlope = -0.32
    $upperClip = New-HalfPlaneClip $cutYAt50 $cutSlope $gapHalf $true
    $lowerClip = New-HalfPlaneClip $cutYAt50 $cutSlope $gapHalf $false

    $sUpperWhite = [System.Windows.Media.Geometry]::Combine($sFull, $upperClip, [System.Windows.Media.GeometryCombineMode]::Intersect, $null, 0.01, [System.Windows.Media.ToleranceType]::Absolute)
    $sLowerCrimson = [System.Windows.Media.Geometry]::Combine($sFull, $lowerClip, [System.Windows.Media.GeometryCombineMode]::Intersect, $null, 0.01, [System.Windows.Media.ToleranceType]::Absolute)

    $dv = New-Object System.Windows.Media.DrawingVisual
    $dc = $dv.RenderOpen()
    $dc.PushTransform((New-Object System.Windows.Media.ScaleTransform($scale, $scale)))

    # 1. Obsidian Studio vertical surface gradient (#181E29 -> #0D1016)
    $bgBrush = New-Object System.Windows.Media.LinearGradientBrush(
        (New-ColorFromHex "#181E29"),
        (New-ColorFromHex "#0D1016"),
        (New-Object System.Windows.Point(0.5, 0.0)),
        (New-Object System.Windows.Point(0.5, 1.0)))
    $bgBrush.Freeze()
    $dc.DrawGeometry($bgBrush, $null, $squircleOuter)

    # 2. Subtle top-ambient studio sheen clipped inside squircle
    $dc.PushClip($squircleOuter)
    $sheenBrush = New-Object System.Windows.Media.RadialGradientBrush(
        (New-ColorFromHex "#2A3548" 55),
        (New-ColorFromHex "#0D1016" 0))
    $sheenBrush.Center = New-Object System.Windows.Point(0.5, 0.14)
    $sheenBrush.GradientOrigin = New-Object System.Windows.Point(0.5, 0.10)
    $sheenBrush.RadiusX = 0.65
    $sheenBrush.RadiusY = 0.50
    $sheenBrush.Freeze()
    $dc.DrawRectangle($sheenBrush, $null, (New-Object System.Windows.Rect(0, 0, 100, 100)))

    # Soft subtle crimson ambient glow behind lower cut (larger sizes only so small icons stay razor crisp)
    if ($size -ge 32) {
        $glowBrush = New-Object System.Windows.Media.RadialGradientBrush(
            (New-ColorFromHex "#E5484D" 32),
            (New-ColorFromHex "#E5484D" 0))
        $glowBrush.Center = New-Object System.Windows.Point(0.56, 0.68)
        $glowBrush.GradientOrigin = New-Object System.Windows.Point(0.56, 0.68)
        $glowBrush.RadiusX = 0.36
        $glowBrush.RadiusY = 0.32
        $glowBrush.Freeze()
        $dc.DrawRectangle($glowBrush, $null, (New-Object System.Windows.Rect(0, 0, 100, 100)))
    }
    $dc.Pop()

    # 3. Crisp 1px subtle inner rim highlight (#2E384B top -> #1C2330 bottom)
    $rimBrush = New-Object System.Windows.Media.LinearGradientBrush(
        (New-ColorFromHex "#2E384B"),
        (New-ColorFromHex "#1C2330"),
        (New-Object System.Windows.Point(0.5, 0.0)),
        (New-Object System.Windows.Point(0.5, 1.0)))
    $rimBrush.Freeze()
    $rimPen = New-Object System.Windows.Media.Pen($rimBrush, $rimNorm)
    $rimPen.Freeze()
    $dc.DrawGeometry($null, $rimPen, $squircleRim)

    # 4. Geometric S Monogram:
    #    - Upper + middle spine in crisp studio white (#F4F6FA -> #DCE2EC)
    $whiteBrush = New-Object System.Windows.Media.LinearGradientBrush(
        (New-ColorFromHex "#F4F6FA"),
        (New-ColorFromHex "#DCE2EC"),
        (New-Object System.Windows.Point(0.3, 0.0)),
        (New-Object System.Windows.Point(0.7, 1.0)))
    $whiteBrush.Freeze()
    $dc.DrawGeometry($whiteBrush, $null, $sUpperWhite)

    #    - Lower diagonal crimson accent sweep (#F05A5F -> #E5484D)
    $crimsonBrush = New-Object System.Windows.Media.LinearGradientBrush(
        (New-ColorFromHex "#F05A5F"),
        (New-ColorFromHex "#E5484D"),
        (New-Object System.Windows.Point(0.2, 0.0)),
        (New-Object System.Windows.Point(0.8, 1.0)))
    $crimsonBrush.Freeze()
    $dc.DrawGeometry($crimsonBrush, $null, $sLowerCrimson)

    $dc.Pop()
    $dc.Close()

    $rtb = New-Object System.Windows.Media.Imaging.RenderTargetBitmap($renderSize, $renderSize, 96, 96, [System.Windows.Media.PixelFormats]::Pbgra32)
    $rtb.Render($dv)
    $rtb.Freeze()

    $enc = New-Object System.Windows.Media.Imaging.PngBitmapEncoder
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($rtb))
    $msHigh = New-Object System.IO.MemoryStream
    $enc.Save($msHigh)
    $msHigh.Position = 0

    $hiBmp = New-Object System.Drawing.Bitmap($msHigh)
    $targetBmp = New-Object System.Drawing.Bitmap($size, $size, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($targetBmp)
    $g.CompositingMode = [System.Drawing.Drawing2D.CompositingMode]::SourceCopy
    $g.CompositingQuality = [System.Drawing.Drawing2D.CompositingQuality]::HighQuality
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
    $g.DrawImage($hiBmp, 0, 0, $size, $size)
    $g.Dispose()
    $hiBmp.Dispose()
    $msHigh.Dispose()

    $msOut = New-Object System.IO.MemoryStream
    $targetBmp.Save($msOut, [System.Drawing.Imaging.ImageFormat]::Png)
    $targetBmp.Dispose()
    return $msOut.ToArray()
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$frames = @()
foreach ($sz in $sizes) {
    $pngBytes = Render-IconFramePng $sz
    $frames += [PSCustomObject]@{
        Size = $sz
        Bytes = $pngBytes
    }
}

# Write preview 256x256 PNG
if (-not [string]::IsNullOrWhiteSpace($OutPreviewPng)) {
    $frame256 = $frames | Where-Object { $_.Size -eq 256 } | Select-Object -First 1
    if ($frame256) {
        [System.IO.File]::WriteAllBytes($OutPreviewPng, $frame256.Bytes)
    }
}

# Write multi-resolution Vista+/Win11 PNG-compressed ICO
$icoStream = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($icoStream)

# ICONDIR (6 bytes)
$bw.Write([UInt16]0)
$bw.Write([UInt16]1)
$bw.Write([UInt16]$frames.Count)

$offset = 6 + (16 * $frames.Count)
foreach ($f in $frames) {
    $dimByte = if ($f.Size -ge 256) { [byte]0 } else { [byte]$f.Size }
    $bw.Write($dimByte)                 # bWidth
    $bw.Write($dimByte)                 # bHeight
    $bw.Write([byte]0)                  # bColorCount
    $bw.Write([byte]0)                  # bReserved
    $bw.Write([UInt16]1)                # wPlanes
    $bw.Write([UInt16]32)               # wBitCount
    $bw.Write([UInt32]$f.Bytes.Length)  # dwBytesInRes
    $bw.Write([UInt32]$offset)          # dwImageOffset
    $offset += $f.Bytes.Length
}

foreach ($f in $frames) {
    $bw.Write($f.Bytes, 0, $f.Bytes.Length)
}
$bw.Flush()

$outDir = Split-Path -Parent $OutIco
if (-not [string]::IsNullOrEmpty($outDir) -and -not (Test-Path $outDir)) {
    New-Item -ItemType Directory -Path $outDir -Force | Out-Null
}
[System.IO.File]::WriteAllBytes($OutIco, $icoStream.ToArray())
$bw.Dispose()
$icoStream.Dispose()

Write-Output ("Generated ICO: " + $OutIco + " (" + (Get-Item $OutIco).Length + " bytes)")
foreach ($f in $frames) {
    Write-Output ("  Frame " + $f.Size + "x" + $f.Size + ": " + $f.Bytes.Length + " bytes (PNG RGBA)")
}
if (-not [string]::IsNullOrWhiteSpace($OutPreviewPng)) {
    Write-Output ("Generated Preview PNG: " + $OutPreviewPng + " (" + (Get-Item $OutPreviewPng).Length + " bytes)")
}
