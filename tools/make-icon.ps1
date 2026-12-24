# Draws DockLyrics' icon (three lyric bars, the middle one lit) and writes assets\docklyrics-256.png and src\docklyrics.ico.
# Run with Windows PowerShell: powershell -ExecutionPolicy Bypass -File tools\make-icon.ps1
Add-Type -AssemblyName System.Drawing
$root = Split-Path $PSScriptRoot -Parent

function Rounded([System.Drawing.Graphics]$g, [System.Drawing.Brush]$b, [float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = 2 * $r
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); $g.FillPath($b, $p); $p.Dispose()
}

function Draw([int]$n) {
    $bmp = New-Object System.Drawing.Bitmap $n, $n, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'
    $s = $n / 256.0
    Rounded $g (New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 28, 30, 36))) (8 * $s) (8 * $s) (240 * $s) (240 * $s) (58 * $s)
    $dim = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(95, 255, 255, 255))
    $lit = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 127, 196, 235))
    Rounded $g $dim (52 * $s) (68 * $s) (100 * $s) (22 * $s) (11 * $s)
    Rounded $g $lit (52 * $s) (115 * $s) (152 * $s) (26 * $s) (13 * $s)
    Rounded $g $dim (52 * $s) (166 * $s) (124 * $s) (22 * $s) (11 * $s)
    $g.Dispose()
    $bmp
}

function Png([System.Drawing.Bitmap]$bmp) {
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    , $ms.ToArray()
}

New-Item -ItemType Directory -Force "$root\assets" | Out-Null
(Draw 256).Save("$root\assets\docklyrics-256.png", [System.Drawing.Imaging.ImageFormat]::Png)

# An .ico whose pictures are PNGs (Windows Vista and later read that).
$sizes = 16, 24, 32, 48, 64, 256
$pngs = $sizes | ForEach-Object { Png (Draw $_) }
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $n = $sizes[$i]; $b = if ($n -ge 256) { 0 } else { $n }
    $w.Write([byte]$b); $w.Write([byte]$b); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$pngs[$i].Length); $w.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $w.Write($p) }
[System.IO.File]::WriteAllBytes("$root\src\docklyrics.ico", $out.ToArray())
"icon written"
