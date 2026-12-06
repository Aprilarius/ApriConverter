param([string]$OutputDirectory = (Join-Path $PSScriptRoot 'assets'))
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force -Path $OutputDirectory | Out-Null

# Code-native artwork: four media tracks converge into a compact spectrum.
# No external images, fonts, downloads or generative assets are needed.
$palette = @('#FF9B82','#7BDCE5','#CDB9FF','#FFBC85')
function Color([string]$hex) { [Drawing.ColorTranslator]::FromHtml($hex) }
function RoundedPath([single]$x,[single]$y,[single]$w,[single]$h,[single]$r) {
    $p = [Drawing.Drawing2D.GraphicsPath]::new()
    $d = 2 * $r
    $p.AddArc($x,$y,$d,$d,180,90); $p.AddArc(($x+$w-$d),$y,$d,$d,270,90)
    $p.AddArc(($x+$w-$d),($y+$h-$d),$d,$d,0,90); $p.AddArc($x,($y+$h-$d),$d,$d,90,90)
    $p.CloseFigure(); return $p
}
function PaintLogo([Drawing.Graphics]$g,[int]$size) {
    $g.SmoothingMode = 'AntiAlias'
    $g.Clear([Drawing.Color]::Transparent)
    $gap=$size*.055; $inset=$size*.12; $tile=($size-2*$inset-$gap)/2
    for ($i=0; $i -lt 4; $i++) {
        $x=$inset+($i%2)*($tile+$gap); $y=$inset+[Math]::Floor($i/2)*($tile+$gap)
        $shape=RoundedPath $x $y $tile $tile ($tile*.27)
        $brush=[Drawing.SolidBrush]::new((Color $palette[$i]))
        $g.FillPath($brush,$shape); $brush.Dispose(); $shape.Dispose()
    }
}

# Multi-resolution ICO used by Setup, Explorer, Start menu, and the executable.
$masterPng = Join-Path $OutputDirectory 'apriconverter-icon.png'
$masterBitmap = if (Test-Path -LiteralPath $masterPng) { [Drawing.Bitmap]::new($masterPng) } else { $null }
$iconPath=Join-Path $OutputDirectory 'apriconverter.ico'
$icon=[IO.BinaryWriter]::new([IO.File]::Create($iconPath))
try {
    $sizes=@(16,24,32,48,64,128,256); $images=@()
    foreach($size in $sizes) {
        $bitmap=[Drawing.Bitmap]::new($size,$size)
        $g=[Drawing.Graphics]::FromImage($bitmap)
        if ($masterBitmap) {
            $g.SmoothingMode = 'AntiAlias'
            $g.InterpolationMode = 'HighQualityBicubic'
            $g.PixelOffsetMode = 'HighQuality'
            $g.CompositingQuality = 'HighQuality'
            $g.Clear([Drawing.Color]::Transparent)
            $g.DrawImage($masterBitmap, 0, 0, $size, $size)
        } else {
            PaintLogo $g $size
        }
        $memory=[IO.MemoryStream]::new(); $bitmap.Save($memory,[Drawing.Imaging.ImageFormat]::Png)
        $images+= ,$memory.ToArray(); $memory.Dispose(); $g.Dispose(); $bitmap.Dispose()
    }
    $icon.Write([uint16]0); $icon.Write([uint16]1); $icon.Write([uint16]$sizes.Count)
    $offset=6+16*$sizes.Count
    for($i=0;$i -lt $sizes.Count;$i++) {
        $dimension=if($sizes[$i] -eq 256){0}else{$sizes[$i]}
        $icon.Write([byte]$dimension); $icon.Write([byte]$dimension)
        $icon.Write([byte]0); $icon.Write([byte]0); $icon.Write([uint16]1); $icon.Write([uint16]32)
        $icon.Write([uint32]$images[$i].Length); $icon.Write([uint32]$offset)
        $offset+=$images[$i].Length
    }
    foreach($bytes in $images) { $icon.Write([byte[]]$bytes) }
} finally {
    $icon.Dispose()
    if ($masterBitmap) { $masterBitmap.Dispose() }
}

Write-Output "Created multi-size application icon in $OutputDirectory"

