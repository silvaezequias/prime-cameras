param([Parameter(Mandatory = $true)][string]$OutDir)
# Gera icon.ico e icon.png do Prime Câmeras, no padrão dos apps da Magistral Prime:
# grade de 64, quadrado preto com cantos de 15, desenho branco e detalhe cinza #8C8C8C.
Add-Type -AssemblyName System.Drawing

function Add-Box($g, $color, [single]$k, [single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $x *= $k; $y *= $k; $w *= $k; $h *= $k; $d = [Math]::Max(0.1, 2 * $r * $k)
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    $b = New-Object System.Drawing.SolidBrush $color
    $g.FillPath($b, $p); $b.Dispose(); $p.Dispose()
}
function New-IconBitmap([int]$s) {
    $bmp = New-Object System.Drawing.Bitmap $s, $s, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'; $g.PixelOffsetMode = 'HighQuality'; $g.Clear([System.Drawing.Color]::Transparent)
    $k = $s / 64
    $black = [System.Drawing.Color]::Black; $white = [System.Drawing.Color]::White; $gray = [System.Drawing.Color]::FromArgb(140, 140, 140)
    Add-Box $g $black $k 0 0 64 64 15
    # suporte (cinza), corpo da câmera (branco) e lente
    Add-Box $g $gray $k 27 38 10 14 3
    Add-Box $g $gray $k 18 47 28 7 3.5
    Add-Box $g $white $k 8 12 48 29 9
    Add-Box $g $black $k 31 17.5 18 18 9
    Add-Box $g $white $k 37 23.5 6 6 3
    $g.Dispose()
    return $bmp
}
New-Item -ItemType Directory -Force $OutDir | Out-Null
$sizes = 16, 20, 24, 32, 40, 48, 64, 256
$pngs = foreach ($s in $sizes) {
    $b = New-IconBitmap $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $b.Save((Join-Path $OutDir 'icon.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    , $ms.ToArray()
}
$out = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter $out
$bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $dim = if ($sizes[$i] -ge 256) { 0 } else { $sizes[$i] }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([UInt16]0); $bw.Write([UInt16]1); $bw.Write([UInt16]32)
    $bw.Write([UInt32]$pngs[$i].Length); $bw.Write([UInt32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($png in $pngs) { $bw.Write($png) }
$bw.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $OutDir 'icon.ico'), $out.ToArray())
