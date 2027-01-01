# The looks of Twinpad's icon, drawn with WPF on a 256 x 256 field; used by Make-Icon.ps1. Any of them can become pad.ico: change $PadLook, then run Make-Icon.ps1 -Pad.
#   Pen = a leaf and a pencil, Fold = a folded corner, Curl = a curled corner, Paper = a pale tile with its corner turned up, Notepad = a bound pad, Leaves = two leaves, Tile = a sheet on a purple tile
$PadLook = 'Pen'
$PadLooks = 'Pen', 'Fold', 'Curl', 'Paper', 'Notepad', 'Leaves', 'Tile'
Add-Type -AssemblyName PresentationCore, WindowsBase

# The PNG of one look in one size.
function Get-PadPng([int]$size, [string]$look) {
    $px = 256.0 / $size; $small = $size -le 24
    function Brush([string]$from, [string]$to, [double]$x0 = 0, [double]$y0 = 0, [double]$x1 = 1, [double]$y1 = 1) {
        $c = [Windows.Media.ColorConverter]
        if (-not $to) { return New-Object Windows.Media.SolidColorBrush ($c::ConvertFromString($from)) }
        New-Object Windows.Media.LinearGradientBrush ($c::ConvertFromString($from)), ($c::ConvertFromString($to)), (New-Object Windows.Point $x0, $y0), (New-Object Windows.Point $x1, $y1)
    }
    function Pen([string]$color, [double]$width) {
        $p = New-Object Windows.Media.Pen (Brush $color), ([Math]::Max($width, $px)); $p.LineJoin = 'Round'; $p
    }
    function Snap([double]$v) { if ($size -gt 48) { $v } else { [Math]::Round($v / $px, [MidpointRounding]::AwayFromZero) * $px } }
    function Box($brush, [double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
        $dc.DrawRoundedRectangle($brush, $null, (New-Object Windows.Rect $x, $y, $w, $h), $r, $r)
    }
    function Shape($brush, $pen, [string]$path) { $dc.DrawGeometry($brush, $pen, [Windows.Media.Geometry]::Parse($path)) }
    # A framed sheet and a line of text lie on whole pixels in the small sizes.
    function Sheet([double]$x, [double]$y, [double]$w, [double]$h, [double]$r) {
        $l = Snap $x; $t = Snap $y; $w = (Snap ($x + $w)) - $l; $h = (Snap ($y + $h)) - $t; $b = [Math]::Max($px, 8)
        Box (Brush $edge) $l $t $w $h $r
        Box $paper ($l + $b) ($t + $b) ($w - 2 * $b) ($h - 2 * $b) ([Math]::Max(0, $r - $b))
    }
    function Line([double]$x, [double]$y, [double]$w, [double]$h, [string]$color = '#B978DB') {
        $l = Snap $x; $t = Snap $y; $w = [Math]::Max($px, (Snap ($x + $w)) - $l); $h = [Math]::Max($px, (Snap $h))
        Box (Brush $color) $l $t $w $h $(if ($small) { 0 } else { $h / 2 })
    }
    # A heading and lines of text below it; the small sizes have room for two lines only.
    function Text([double]$x, [double]$y, [double]$heading, [double[]]$widths, [double]$step = 30) {
        if ($small) {
            Line $x $y $heading 20 $dark
            Line $x ($y + 48) $widths[0] 14
            Line $x ($y + 86) $widths[1] 14
            return
        }
        Line $x $y $heading 20 $dark
        for ($i = 0; $i -lt $widths.Count; $i++) { Line $x ($y + 40 + $i * $step) $widths[$i] 14 }
    }

    $dark = '#7719AA'; $edge = '#A64FD0'
    $purple = Brush '#CA64EA' $dark
    $paper = Brush '#FFFFFF' '#EBD3F8' 0 0 0.6 1
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 256.0), ($size / 256.0)))
    switch ($look) {
        'Pen' {
            Sheet 26 10 180 236 26
            Text 60 50 76 112, 84, 52
            $grow = if ($small) { 1.25 } else { 1 }
            $m = New-Object Windows.Media.Matrix
            $m.Scale($grow, $grow); $m.Rotate(-45); $m.Translate($(if ($small) { 100 } else { 116 }), $(if ($small) { 226 } else { 214 }))
            $dc.PushTransform((New-Object Windows.Media.MatrixTransform $m))
            $body = 'M0,0 L34,-19 H138 A14,14 0 0 1 152,-5 V5 A14,14 0 0 1 138,19 H34 Z'
            Shape $null (Pen '#FFFFFF' 8) $body
            Shape $purple $null $body
            Shape (Brush '#F3E2FB') $null 'M0,0 L34,-19 V19 Z'
            Shape (Brush '#4F0E75') $null $(if ($small) { 'M0,0 L24,-13 V13 Z' } else { 'M0,0 L14,-8 V8 Z' })
            $dc.Pop()
        }
        'Fold' {
            Shape $paper (Pen $edge 8) 'M60,12 H156 L216,72 V224 A20,20 0 0 1 196,244 H60 A20,20 0 0 1 40,224 V32 A20,20 0 0 1 60,12 Z'
            Shape $purple (Pen $edge 8) 'M156,12 V56 A16,16 0 0 0 172,72 H216 Z'
            Text 72 92 72 112, 94, 64 28
        }
        'Curl' {
            Shape $paper (Pen $edge 8) 'M62,12 H194 A22,22 0 0 1 216,34 V168 C200,212 176,236 132,244 H62 A22,22 0 0 1 40,222 V34 A22,22 0 0 1 62,12 Z'
            Shape $purple (Pen $edge 8) 'M216,168 C196,182 172,180 152,176 C160,200 152,228 132,244 C176,236 204,212 216,168 Z'
            Text 70 48 76 116, 96, 62
        }
        'Paper' {
            Shape (Brush '#FDF8FF' '#DDB5F2') (Pen '#B45FDB' 6) 'M60,10 H196 A50,50 0 0 1 246,60 V172 L172,246 H60 A50,50 0 0 1 10,196 V60 A50,50 0 0 1 60,10 Z'
            Shape $purple $null 'M246,172 H196 A24,24 0 0 0 172,196 V246 Z'
            Text 54 62 92 148, 118, 76 36
        }
        'Notepad' {
            Sheet 30 14 192 236 28
            Shape $purple $null 'M30,78 V42 A28,28 0 0 1 58,14 H194 A28,28 0 0 1 222,42 V78 Z'
            foreach ($x in 72, 118, 164) { Line $x 38 16 16 '#FFFFFF' }
            Text 66 104 76 124, 102, 68
        }
        'Leaves' {
            $dc.PushTransform((New-Object Windows.Media.RotateTransform 9, 128, 128)); Box $purple 50 30 156 200 20; $dc.Pop()
            $dc.PushTransform((New-Object Windows.Media.RotateTransform -5, 128, 128))
            Sheet 40 24 164 208 22
            Text 68 60 70 108, 90, 104, 58
            $dc.Pop()
        }
        'Tile' {
            Box $purple 8 8 240 240 52
            Box (Brush '#FCF7FF') 62 44 132 168 14
            Text 82 68 62 92, 74, 88, 50 25
        }
        default { throw "No such look of Twinpad's icon: $look" }
    }
    $dc.Close()
    $bmp = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bmp.Render($visual)
    $png = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $png.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bmp))
    $ms = New-Object IO.MemoryStream
    $png.Save($ms)
    , $ms.ToArray()
}
