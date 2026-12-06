$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing
$desktop = Join-Path (Split-Path -Parent $PSScriptRoot) 'src/Invensys.Bmw.Desktop/public'
$bitmap = [System.Drawing.Bitmap]::new(256, 256)
$graphics = [System.Drawing.Graphics]::FromImage($bitmap)
$graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
$graphics.Clear([System.Drawing.Color]::Transparent)
$background = [System.Drawing.SolidBrush]::new([System.Drawing.Color]::FromArgb(19, 50, 86))
$rim = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(218, 236, 255), 13)
$needle = [System.Drawing.Pen]::new([System.Drawing.Color]::FromArgb(111, 194, 255), 15)
$rim.StartCap = $rim.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$needle.StartCap = $needle.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
$plate = [System.Drawing.Drawing2D.GraphicsPath]::new()
$plate.AddArc(9, 9, 64, 64, 180, 90)
$plate.AddArc(183, 9, 64, 64, 270, 90)
$plate.AddArc(183, 183, 64, 64, 0, 90)
$plate.AddArc(9, 183, 64, 64, 90, 90)
$plate.CloseFigure()
try {
    $graphics.FillPath($background, $plate)
    $graphics.DrawArc($rim, 56, 57, 144, 144, 144, 252)
    $graphics.DrawLine($needle, 128, 129, 166, 86)
    $graphics.DrawLine($rim, 101, 179, 155, 179)
    $bitmap.Save((Join-Path $desktop 'app-icon.png'), [System.Drawing.Imaging.ImageFormat]::Png)

    $pngBytes = [System.IO.File]::ReadAllBytes((Join-Path $desktop 'app-icon.png'))
    $stream = [System.IO.File]::Create((Join-Path $desktop 'app-icon.ico'))
    $writer = [System.IO.BinaryWriter]::new($stream)
    try {
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]1)
        $writer.Write([uint32]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$pngBytes.Length)
        $writer.Write([uint32]22)
        $writer.Write($pngBytes)
    } finally { $writer.Dispose() }
} finally {
    $plate.Dispose()
    $needle.Dispose()
    $rim.Dispose()
    $background.Dispose()
    $graphics.Dispose()
    $bitmap.Dispose()
}
