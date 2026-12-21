# Generate the original BotHead window and notification-area icon at Windows DPI scales.
param([ValidateSet('All','BotHead','TrayWatching','TrayControl','TrayPaused')][string]$Style='All')
$ErrorActionPreference = 'Stop'
if ($Style -eq 'All') {
    foreach ($name in 'BotHead','TrayWatching','TrayControl','TrayPaused') { & $PSCommandPath -Style $name }
    return
}
Add-Type -AssemblyName System.Drawing
function New-RoundedIconPath([float]$X, [float]$Y, [float]$Width, [float]$Height, [float]$Radius) {
    $p = [Drawing.Drawing2D.GraphicsPath]::new()
    $d = 2 * $Radius
    $p.AddArc($X, $Y, $d, $d, 180, 90)
    $p.AddArc($X + $Width - $d, $Y, $d, $d, 270, 90)
    $p.AddArc($X + $Width - $d, $Y + $Height - $d, $d, $d, 0, 90)
    $p.AddArc($X, $Y + $Height - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}
$target = Join-Path $PSScriptRoot ("..\BotHead\" + $Style + ".ico")
$accent = switch($Style) {
    'BotHead' { '#66E7BB' }
    'TrayWatching' { '#FFC364' }
    'TrayControl' { '#FF7975' }
    'TrayPaused' { '#A2B1C3' }
}
$sizes = @(16,20,24,32,40,48,64,128,256)
$icons = foreach ($size in $sizes) {
    $image = [Drawing.Bitmap]::new($size,$size,[Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $canvas = [Drawing.Graphics]::FromImage($image)
    $canvas.SmoothingMode = [Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $canvas.ScaleTransform(($size / 64.0), ($size / 64.0))
    $mint = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml($accent))
    $ink = [Drawing.SolidBrush]::new([Drawing.ColorTranslator]::FromHtml('#0D2928'))
    $paths = @((New-RoundedIconPath 2 2 60 60 18),(New-RoundedIconPath 11 15 42 34 12),
               (New-RoundedIconPath 20 25 6 14 3),(New-RoundedIconPath 38 25 6 14 3))
    $canvas.FillPath($mint,$paths[0])
    switch($Style) {
        'TrayWatching' {
            $eye = [Drawing.Drawing2D.GraphicsPath]::new()
            $eye.AddBezier(7,32,20,8,44,8,57,32)
            $eye.AddBezier(57,32,44,56,20,56,7,32)
            $canvas.FillPath($ink,$eye)
            $canvas.FillEllipse($mint,20,20,24,24)
            $canvas.FillEllipse($ink,26,26,12,12)
            $eye.Dispose()
        }
        'TrayControl' {
            $arrow = [Drawing.PointF[]]@(
                [Drawing.PointF]::new(14,11),[Drawing.PointF]::new(53,31),[Drawing.PointF]::new(37,35),
                [Drawing.PointF]::new(48,48),[Drawing.PointF]::new(40,54),[Drawing.PointF]::new(29,40),
                [Drawing.PointF]::new(20,52))
            $canvas.FillPolygon($ink,$arrow)
        }
        'TrayPaused' {
            $canvas.FillRectangle($ink,16,15,12,34)
            $canvas.FillRectangle($ink,36,15,12,34)
        }
        default {
            $canvas.FillPath($ink,$paths[1])
            $canvas.FillPath($mint,$paths[2])
            $canvas.FillPath($mint,$paths[3])
        }
    }
    $png = [IO.MemoryStream]::new()
    $image.Save($png, [Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{Size = $size; Bytes = $png.ToArray()}
    $png.Dispose()
    $canvas.Dispose()
    $image.Dispose()
    $mint.Dispose()
    $ink.Dispose()
    foreach ($path in $paths) { $path.Dispose() }
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create($target))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$icons.Count)
    $offset = 6 + 16 * $icons.Count
    foreach ($icon in $icons) {
        $writer.Write([byte]($icon.Size % 256))
        $writer.Write([byte]($icon.Size % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([int]$icon.Bytes.Length)
        $writer.Write([int]$offset)
        $offset += $icon.Bytes.Length
    }
    foreach ($icon in $icons) { $writer.Write([byte[]]$icon.Bytes) }
} finally {
    $writer.Dispose()
}
