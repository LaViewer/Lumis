# Draws the app logo (small frame growing into a big one = upscaling, with a light spark = HDR)
param([string]$OutDir)
Add-Type -AssemblyName System.Drawing
function RoundRect([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath; $d = $r * 2
  $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
  $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90); $p.CloseFigure(); return $p
}
function Spark([float]$cx, [float]$cy, [float]$r) {
  $p = New-Object System.Drawing.Drawing2D.GraphicsPath
  $k = $r * 0.22
  $pts = [System.Drawing.PointF[]]@(
    (New-Object System.Drawing.PointF $cx, ($cy - $r)), (New-Object System.Drawing.PointF ($cx + $k), ($cy - $k)),
    (New-Object System.Drawing.PointF ($cx + $r), $cy), (New-Object System.Drawing.PointF ($cx + $k), ($cy + $k)),
    (New-Object System.Drawing.PointF $cx, ($cy + $r)), (New-Object System.Drawing.PointF ($cx - $k), ($cy + $k)),
    (New-Object System.Drawing.PointF ($cx - $r), $cy), (New-Object System.Drawing.PointF ($cx - $k), ($cy - $k)))
  $p.AddPolygon($pts); return $p
}
function New-Logo([int]$size) {
  $bmp = New-Object System.Drawing.Bitmap $size, $size
  $g = [System.Drawing.Graphics]::FromImage($bmp)
  $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
  $s = $size / 256.0
  $rect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
  $bgPath = RoundRect 0 0 $size $size (58 * $s)
  $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(255, 124, 92, 255)), ([System.Drawing.Color]::FromArgb(255, 34, 211, 238)), 45
  $g.FillPath($bg, $bgPath)
  $sh = New-Object System.Drawing.Drawing2D.LinearGradientBrush $rect, ([System.Drawing.Color]::FromArgb(0, 0, 0, 0)), ([System.Drawing.Color]::FromArgb(60, 12, 8, 40)), 90
  $g.FillPath($sh, $bgPath)
  # big frame (output)
  $pen = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), (17 * $s); $pen.LineJoin = 'Round'
  $g.DrawPath($pen, (RoundRect (78 * $s) (50 * $s) (128 * $s) (128 * $s) (26 * $s)))
  # small frame (input), solid
  $fill = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 255, 255))
  $g.FillPath($fill, (RoundRect (44 * $s) (146 * $s) (66 * $s) (66 * $s) (16 * $s)))
  # arrow from small to big corner
  $ap = New-Object System.Drawing.Pen ([System.Drawing.Color]::White), (15 * $s); $ap.StartCap = 'Round'; $ap.EndCap = 'Round'
  $g.DrawLine($ap, (124 * $s), (132 * $s), (160 * $s), (96 * $s))
  $g.DrawLine($ap, (160 * $s), (96 * $s), (160 * $s), (126 * $s))
  $g.DrawLine($ap, (160 * $s), (96 * $s), (130 * $s), (96 * $s))
  # spark (HDR light)
  $sp = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 226, 140))
  $g.FillPath($sp, (Spark (206 * $s) (50 * $s) (30 * $s)))
  $g.Dispose(); return $bmp
}
$big = New-Logo 512
$big.Save((Join-Path $OutDir 'logo.png'), [System.Drawing.Imaging.ImageFormat]::Png)
$sizes = 16, 24, 32, 48, 64, 128, 256
$pngs = foreach ($sz in $sizes) { $b = New-Logo $sz; $ms = New-Object IO.MemoryStream; $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png); $b.Dispose(); , $ms.ToArray() }
$fs = [IO.File]::Create((Join-Path $OutDir 'icon.ico')); $bw = New-Object IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
  $sz = $sizes[$i]; $w = if ($sz -ge 256) { 0 } else { $sz }
  $bw.Write([byte]$w); $bw.Write([byte]$w); $bw.Write([byte]0); $bw.Write([byte]0)
  $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset); $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close(); "ok"
