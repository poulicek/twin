# Generates app.ico: warm orange rounded tile (Salamander / Explorer-like) with two side-by-side cream panes; with -Pad pad.ico (Twinpad): the same tile in purple with one sheet of text.
param([switch]$Pad, [string]$Out = (Join-Path $PSScriptRoot $(if ($Pad) { "..\pad.ico" } else { "..\app.ico" })))
Add-Type -AssemblyName System.Drawing

function C([string]$hex, [int]$a = 255) {
    $hex = $hex.TrimStart('#')
    return [System.Drawing.Color]::FromArgb($a, [Convert]::ToInt32($hex.Substring(0, 2), 16),
        [Convert]::ToInt32($hex.Substring(2, 2), 16), [Convert]::ToInt32($hex.Substring(4, 2), 16))
}
function PF([float]$x, [float]$y) { return New-Object System.Drawing.PointF -ArgumentList $x, $y }
function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90); $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90); $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure(); return $p
}

function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = [float]$size; $u = $s / 256.0
    $margin = 8 * $u      # (not $pad: names ignore case, it would be the switch)
    $bg = New-RoundedPath $margin $margin ($s - 2 * $margin) ($s - 2 * $margin) (52 * $u)
    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush((PF 0 0), (PF $s $s), (C $(if ($Pad) { '#CA64EA' } else { '#FFC12E' })), (C $(if ($Pad) { '#7719AA' } else { '#F5690B' })))
    $g.FillPath($grad, $bg)
    if ($Pad) {
        # one sheet: a heading and lines of text
        $x = 62 * $u; $top = 44 * $u
        $g.FillPath((New-Object System.Drawing.SolidBrush (C '#FCF7FF')), (New-RoundedPath $x $top (132 * $u) (168 * $u) (14 * $u)))
        $g.FillPath((New-Object System.Drawing.SolidBrush (C '#7719AA')), (New-RoundedPath ($x + 20 * $u) ($top + 24 * $u) (62 * $u) (18 * $u) (6 * $u)))
        $i = 0
        foreach ($rw in 92, 74, 88, 50) {
            $g.FillPath((New-Object System.Drawing.SolidBrush (C '#B978DB')), (New-RoundedPath ($x + 20 * $u) ($top + (62 + $i * 25) * $u) ($rw * $u) (12 * $u) (5 * $u)))
            $i++
        }
        $g.Dispose()
        return $bmp
    }
    # two panes
    $top = 58 * $u; $h = 140 * $u; $w = 78 * $u; $gap = 12 * $u; $x0 = (256 * $u - 2 * $w - $gap) / 2
    foreach ($i in 0, 1) {
        $x = $x0 + $i * ($w + $gap)
        $path = New-RoundedPath $x $top $w $h (12 * $u)
        $fill = if ($i -eq 0) { C '#FFF7E8' } else { C '#FFDDA6' }
        $g.FillPath((New-Object System.Drawing.SolidBrush $fill), $path)
        # list rows
        $rowCol = if ($i -eq 0) { C '#F2A02B' } else { C '#E5821C' }
        for ($r = 0; $r -lt 4; $r++) {
            $ry = $top + (22 + $r * 28) * $u
            $rwBase = if ($r % 2 -eq 0) { 50 } else { 38 }
            $rw = $rwBase * $u
            $g.FillPath((New-Object System.Drawing.SolidBrush $rowCol), (New-RoundedPath ($x + 14 * $u) $ry $rw (10 * $u) (4 * $u)))
        }
    }
    $g.Dispose()
    return $bmp
}

$sizes = 256, 64, 48, 32, 24, 16
$pngs = foreach ($sz in $sizes) {
    $b = Draw-Icon $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    , $ms.ToArray()
}
$fs = [System.IO.File]::Create($Out)
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $sz = $sizes[$i]; $d = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$d); $bw.Write([byte]$d); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Close(); $fs.Close()
Write-Host "Wrote $Out"
