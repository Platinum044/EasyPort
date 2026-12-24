using namespace System.Drawing
using namespace System.Drawing.Drawing2D
using namespace System.Drawing.Imaging
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

function New-PanelFrame([int]$size) {
    # Render each frame from its vector geometry at four times the target resolution.
    $hi = [Bitmap]::new(4*$size,4*$size,[PixelFormat]::Format32bppPArgb)
    $g=[Graphics]::FromImage($hi)
    $g.SmoothingMode=[SmoothingMode]::AntiAlias
    $g.PixelOffsetMode=[PixelOffsetMode]::Half
    $g.ScaleTransform(($size/16),($size/16))
    $g.TranslateTransform(0,5)
    # A single open display outline. The inlet interrupts its left edge.
    $frame = [GraphicsPath]::new()
    $frame.AddLine(13,16,13,14)
    $frame.AddArc(13,8,12,12,180,90)
    $frame.AddLine(19,8,54,8)
    $frame.AddArc(48,8,12,12,270,90)
    $frame.AddLine(60,14,60,40)
    $frame.AddArc(48,34,12,12,0,90)
    $frame.AddLine(54,46,19,46)
    $frame.AddArc(13,34,12,12,90,90)
    $frame.AddLine(13,40,13,38)
    $width = if($size -le 20){5.7}else{4.8}
    $line=[Pen]::new([ColorTranslator]::FromHtml('#7E878D'),$width)
    $line.StartCap=$line.EndCap=[LineCap]::Round
    $line.LineJoin=[LineJoin]::Round
    $g.DrawPath($line,$frame)
    $line.Color=[ColorTranslator]::FromHtml('#71848E')
    $arrow=[GraphicsPath]::new()
    $arrow.AddLine(4,27,38,27)
    $arrow.StartFigure()
    $arrow.AddLine(29,17,39,27)
    $arrow.AddLine(39,27,29,37)
    $g.DrawPath($line,$arrow)
    $arrow.Dispose(); $frame.Dispose(); $line.Dispose()
    $g.Dispose()
    $out=[Bitmap]::new($size,$size,[PixelFormat]::Format32bppArgb)
    $resample=[Graphics]::FromImage($out)
    $resample.InterpolationMode=[InterpolationMode]::HighQualityBicubic
    $resample.PixelOffsetMode=[PixelOffsetMode]::Half
    $resample.DrawImage($hi,[Rectangle]::new(0,0,$size,$size))
    $resample.Dispose(); $hi.Dispose()
    $out
}

$file=Join-Path $PSScriptRoot "EasyPort.ico"
$sizes = @(16,20,24,32,40,48,64,96,128,256)
$entries = foreach ($size in $sizes) {
    $bmp = New-PanelFrame $size
    if($size -eq 64) { $bmp.Save((Join-Path $PSScriptRoot "EasyPort.png"),[ImageFormat]::Png) }
    $stream = [IO.MemoryStream]::new()
    $bmp.Save($stream, [ImageFormat]::Png)
    [pscustomobject]@{Size=$size; Data=$stream.ToArray()}
    $stream.Dispose()
    $bmp.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create($file))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$entries.Count)
    $offset = 6 + 16 * $entries.Count
    foreach ($entry in $entries) {
        $writer.Write([byte]($entry.Size % 256))
        $writer.Write([byte]($entry.Size % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$entry.Data.Length)
        $writer.Write([uint32]$offset)
        $offset += $entry.Data.Length
    }
    foreach ($entry in $entries) { $writer.Write($entry.Data) }
} finally { $writer.Dispose() }
