$ErrorActionPreference='Stop'
Add-Type -AssemblyName System.Drawing
$frames = @()
foreach ($size in @(16,20,24,32,40,48,64,128,256)) {
    $bitmap = [Drawing.Bitmap]::new($size,$size)
    $g=[Drawing.Graphics]::FromImage($bitmap)
    $g.SmoothingMode='AntiAlias'
    $g.PixelOffsetMode='HighQuality'
    $g.ScaleTransform($size/28.0,$size/28.0)
    $path=[Drawing.Drawing2D.GraphicsPath]::new()
    $path.AddArc(0.7,0.7,14,14,180,90)
    $path.AddArc(13.3,0.7,14,14,270,90)
    $path.AddArc(13.3,13.3,14,14,0,90)
    $path.AddArc(0.7,13.3,14,14,90,90)
    $path.CloseFigure()
    $fill=[Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(21,21,21))
    $edge=[Drawing.Pen]::new([Drawing.Color]::FromArgb(132,132,132),0.8)
    $g.FillPath($fill,$path)
    $g.DrawPath($edge,$path)
    foreach ($points in @('9,6 22,6 19,11 6,11','9,13 22,13 19,18 6,18','9,20 19,20 16,23 7,23')) {
        [Drawing.PointF[]]$shape=foreach($item in $points.Split(' ')) {
            $x,$y=$item.Split(',')
            [Drawing.PointF]::new([single]$x,[single]$y)
        }
        $g.FillPolygon([Drawing.Brushes]::White,$shape)
    }
    $mem=[IO.MemoryStream]::new()
    $bitmap.Save($mem,[Drawing.Imaging.ImageFormat]::Png)
    $frames+= [pscustomobject]@{Size=$size;Data=$mem.ToArray()}
    foreach($item in @($mem,$path,$fill,$edge,$g,$bitmap)){$item.Dispose()}
}
$file=Join-Path $PSScriptRoot '..\src\Blackout.ico'
$writer=[IO.BinaryWriter]::new([IO.File]::Create($file))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$frames.Count)
    $offset=6+16*$frames.Count
    foreach($frame in $frames){
        $writer.Write([byte]($frame.Size%256))
        $writer.Write([byte]($frame.Size%256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]$frame.Data.Length)
        $writer.Write([uint32]$offset)
        $offset+=$frame.Data.Length
    }
    foreach($frame in $frames){$writer.Write([byte[]]$frame.Data)}
}finally{$writer.Dispose()}