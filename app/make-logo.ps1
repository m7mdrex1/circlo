# Draws the Circlo logo: a dark rounded square with a hand-drawn "lasso" circle in the brand
# gradient (cyan -> violet -> pink) whose tail overshoots its start, plus a white sparkle.
# Writes Circlo\Assets\circlo.png (1024px), circlo-256.png and a multi-size circlo.ico.
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$assets = Join-Path $PSScriptRoot 'Circlo\Assets'
New-Item -ItemType Directory -Force $assets | Out-Null

function C($r, $g, $b, $a = 255) { [System.Drawing.Color]::FromArgb($a, $r, $g, $b) }

function Draw-Logo([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.InterpolationMode = 'HighQualityBicubic'; $g.PixelOffsetMode = 'HighQuality'
    $s = $size / 1024.0

    # Body: near-black rounded square with a subtle vertical sheen.
    $r = 232 * $s; $pad = 36 * $s; $w = $size - 2 * $pad
    $body = New-Object System.Drawing.Drawing2D.GraphicsPath
    $body.AddArc($pad, $pad, 2 * $r, 2 * $r, 180, 90)
    $body.AddArc($pad + $w - 2 * $r, $pad, 2 * $r, 2 * $r, 270, 90)
    $body.AddArc($pad + $w - 2 * $r, $pad + $w - 2 * $r, 2 * $r, 2 * $r, 0, 90)
    $body.AddArc($pad, $pad + $w - 2 * $r, 2 * $r, 2 * $r, 90, 90)
    $body.CloseFigure()
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF 0, 0), (New-Object System.Drawing.PointF 0, $size), (C 34 34 46), (C 14 14 20)
    $g.FillPath($bg, $body)

    # Brand gradient along the diagonal.
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush (New-Object System.Drawing.PointF (150 * $s), (150 * $s)), (New-Object System.Drawing.PointF (880 * $s), (880 * $s)), (C 34 211 238), (C 244 114 182)
    $blend = New-Object System.Drawing.Drawing2D.ColorBlend 3
    $blend.Colors = @((C 34 211 238), (C 124 92 255), (C 244 114 182)); $blend.Positions = @(0.0, 0.55, 1.0)
    $grad.InterpolationColors = $blend

    # Soft glow under the ring.
    $cx = 500 * $s; $cy = 530 * $s; $R = 268 * $s
    for ($i = 6; $i -ge 1; $i--) {
        $glow = New-Object System.Drawing.Pen ([System.Drawing.Color]::FromArgb(10, 124, 92, 255)), ((96 + $i * 26) * $s)
        $g.DrawEllipse($glow, [float]($cx - $R), [float]($cy - $R), [float](2 * $R), [float](2 * $R))
    }

    # The lasso: a slightly wobbly circle that starts at the lower right and overshoots its start.
    $pts = New-Object System.Collections.Generic.List[System.Drawing.PointF]
    $start = 0.55; $sweep = [Math]::PI * 2 + 0.55
    for ($k = 0; $k -le 120; $k++) {
        $t = $start + $sweep * $k / 120
        $rr = $R * (1 + 0.035 * [Math]::Sin(3 * $t + 0.6)) * (1 - 0.06 * $k / 120)   # gentle hand-drawn wobble, spiralling in
        $pts.Add((New-Object System.Drawing.PointF ([float]($cx + $rr * [Math]::Cos($t))), ([float]($cy + $rr * [Math]::Sin($t)))))
    }
    $pen = New-Object System.Drawing.Pen $grad, (92 * $s)
    $pen.StartCap = 'Round'; $pen.EndCap = 'Round'; $pen.LineJoin = 'Round'
    $g.DrawCurve($pen, $pts.ToArray(), 0.5)

    # Sparkle (four-point star) at the top right.
    $sx = 786 * $s; $sy = 238 * $s; $a = 92 * $s; $b = 22 * $s
    $star = New-Object System.Drawing.Drawing2D.GraphicsPath
    $star.AddPolygon(@(
        (New-Object System.Drawing.PointF $sx, ($sy - $a)), (New-Object System.Drawing.PointF ($sx + $b), ($sy - $b)),
        (New-Object System.Drawing.PointF ($sx + $a), $sy), (New-Object System.Drawing.PointF ($sx + $b), ($sy + $b)),
        (New-Object System.Drawing.PointF $sx, ($sy + $a)), (New-Object System.Drawing.PointF ($sx - $b), ($sy + $b)),
        (New-Object System.Drawing.PointF ($sx - $a), $sy), (New-Object System.Drawing.PointF ($sx - $b), ($sy - $b))))
    $g.FillPath((New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::White)), $star)
    $d = 30 * $s
    $g.FillEllipse((New-Object System.Drawing.SolidBrush (C 255 255 255 200)), [float](700 * $s - $d / 2), [float](346 * $s - $d / 2), [float]$d, [float]$d)

    $g.Dispose()
    return $bmp
}

$master = Draw-Logo 1024
$master.Save("$assets\circlo.png", [System.Drawing.Imaging.ImageFormat]::Png)

# ICO with PNG-compressed entries (supported since Windows Vista).
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($n in $sizes) {
    $big = Draw-Logo ([Math]::Max(256, $n))
    $img = New-Object System.Drawing.Bitmap $n, $n
    $gg = [System.Drawing.Graphics]::FromImage($img); $gg.InterpolationMode = 'HighQualityBicubic'; $gg.PixelOffsetMode = 'HighQuality'
    $gg.DrawImage($big, 0, 0, $n, $n); $gg.Dispose(); $big.Dispose()
    if ($n -eq 256) { $img.Save("$assets\circlo-256.png", [System.Drawing.Imaging.ImageFormat]::Png) }
    $ms = New-Object System.IO.MemoryStream; $img.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $img.Dispose()
    ,$ms.ToArray()
}
$out = New-Object System.IO.MemoryStream; $bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]; $bb = if ($n -ge 256) { 0 } else { $n }
    $bw.Write([byte]$bb); $bw.Write([byte]$bb); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([UInt16]1); $bw.Write([UInt16]32); $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
[System.IO.File]::WriteAllBytes("$assets\circlo.ico", $out.ToArray())
Write-Host "Wrote $assets\circlo.png, circlo-256.png, circlo.ico"
