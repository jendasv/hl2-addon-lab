# Generates addonlab.ico (lambda in a ring + glass flask half full of green-brown liquid, slightly right).
# Usage: powershell -ExecutionPolicy Bypass -File make_icon.ps1   (writes addonlab.ico and addonlab_256.png next to it)
Add-Type -AssemblyName System.Drawing
$ErrorActionPreference = 'Stop'
$dir = Split-Path -Parent $MyInvocation.MyCommand.Path

function New-Color([int]$a, [int]$r, [int]$g, [int]$b) { [System.Drawing.Color]::FromArgb($a, $r, $g, $b) }
function P([float]$x, [float]$y) { New-Object System.Drawing.PointF($x, $y) }

function Draw-Icon([int]$S) {
    $bmp = New-Object System.Drawing.Bitmap($S, $S, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $g.PixelOffsetMode = 'HighQuality'
    $g.Clear([System.Drawing.Color]::Transparent)
    $k = $S / 256.0
    $g.ScaleTransform($k, $k)

    $orange = New-Color 255 247 140 24

    # ring with a dark disc (reads on light and dark taskbars)
    $disc = New-Object System.Drawing.SolidBrush (New-Color 255 24 24 28)
    $g.FillEllipse($disc, 10, 10, 204, 204)
    $ring = New-Object System.Drawing.Pen($orange, 13)
    $g.DrawEllipse($ring, 16, 16, 192, 192)

    # lambda
    $lp = New-Object System.Drawing.Pen($orange, 25)
    $lp.StartCap = 'Flat'; $lp.EndCap = 'Flat'; $lp.LineJoin = 'Miter'
    $long = New-Object System.Drawing.Drawing2D.GraphicsPath
    $long.AddLines([System.Drawing.PointF[]]@((P 62 52), (P 98 52), (P 158 172), (P 182 172)))
    $g.DrawPath($lp, $long)
    $g.DrawLine($lp, (P 118 96), (P 64 176))

    # Erlenmeyer flask in front, right of centre
    $flask = New-Object System.Drawing.Drawing2D.GraphicsPath
    $flask.AddLines([System.Drawing.PointF[]]@(
        (P 172 112), (P 172 152), (P 130 230), (P 132 240), (P 238 240), (P 240 230), (P 198 152), (P 198 112)))
    $flask.CloseFigure()

    # shadow behind the flask so it separates from the lambda
    $shadow = New-Object System.Drawing.Pen((New-Color 200 16 16 18), 14)
    $shadow.LineJoin = 'Round'
    $g.DrawPath($shadow, $flask)

    # glass body
    $glass = New-Object System.Drawing.SolidBrush (New-Color 90 200 225 235)
    $g.FillPath($glass, $flask)

    # liquid: lower half of the flask (clipped to its shape)
    $g.SetClip($flask)
    $liqRect = New-Object System.Drawing.RectangleF(120, 186, 130, 56)
    $liq = New-Object System.Drawing.Drawing2D.LinearGradientBrush($liqRect, (New-Color 245 128 146 52), (New-Color 245 92 70 26), 90.0)
    $g.FillRectangle($liq, $liqRect)
    $surf = New-Object System.Drawing.Pen((New-Color 255 176 196 92), 4)
    $g.DrawLine($surf, (P 120 187), (P 250 187))
    $bub = New-Object System.Drawing.SolidBrush (New-Color 170 214 230 150)
    $g.FillEllipse($bub, 170, 208, 9, 9)
    $g.FillEllipse($bub, 196, 220, 6, 6)
    $g.FillEllipse($bub, 186, 198, 5, 5)
    # glass highlight
    $hl = New-Object System.Drawing.Pen((New-Color 150 255 255 255), 6)
    $hl.StartCap = 'Round'; $hl.EndCap = 'Round'
    $g.DrawLine($hl, (P 179 118), (P 179 152))
    $g.DrawLine($hl, (P 175 162), (P 150 210))
    $g.ResetClip()

    # glass outline and rim
    $edge = New-Object System.Drawing.Pen((New-Color 235 226 240 245), 6)
    $edge.LineJoin = 'Round'
    $g.DrawPath($edge, $flask)
    $rim = New-Object System.Drawing.Pen((New-Color 245 226 240 245), 7)
    $rim.StartCap = 'Round'; $rim.EndCap = 'Round'
    $g.DrawLine($rim, (P 165 112), (P 205 112))

    $g.Dispose()
    return $bmp
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$pngs = @()
foreach ($s in $sizes) {
    $b = Draw-Icon $s
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    if ($s -eq 256) { $b.Save((Join-Path $dir 'addonlab_256.png'), [System.Drawing.Imaging.ImageFormat]::Png) }
    $b.Dispose()
    $pngs += , $ms.ToArray()
}

# ICO with PNG entries
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter($out)
$w.Write([UInt16]0); $w.Write([UInt16]1); $w.Write([UInt16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $len = $pngs[$i].Length
    $dim = if ($s -ge 256) { 0 } else { $s }
    $w.Write([byte]$dim); $w.Write([byte]$dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([UInt16]1); $w.Write([UInt16]32); $w.Write([UInt32]$len); $w.Write([UInt32]$offset)
    $offset += $len
}
foreach ($p in $pngs) { $w.Write($p) }
$w.Flush()
[System.IO.File]::WriteAllBytes((Join-Path $dir 'addonlab.ico'), $out.ToArray())
Write-Output "OK $((Join-Path $dir 'addonlab.ico'))"
