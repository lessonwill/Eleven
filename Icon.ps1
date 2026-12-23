Add-Type -AssemblyName System.Drawing
$image=[Drawing.Bitmap]::new(256,256)
$graphics=[Drawing.Graphics]::FromImage($image)
$graphics.SmoothingMode=[Drawing.Drawing2D.SmoothingMode]::AntiAlias
$shape=[Drawing.Drawing2D.GraphicsPath]::new()
foreach($arc in @(@(0,0,180),@(116,0,270),@(116,116,0),@(0,116,90))){$shape.AddArc($arc[0],$arc[1],140,140,$arc[2],90)}
$shape.CloseFigure()
$graphics.FillPath([Drawing.SolidBrush]::new([Drawing.Color]::FromArgb(20,105,85)), $shape)
function Draw-MarkStroke([int]$x,[Drawing.Color]$color){
  $points=[Drawing.Point[]]@([Drawing.Point]::new($x,186),[Drawing.Point]::new(($x+45),70),[Drawing.Point]::new(($x+83),70),[Drawing.Point]::new(($x+38),186))
  $graphics.FillPolygon([Drawing.SolidBrush]::new($color),$points)
}
Draw-MarkStroke 51 ([Drawing.Color]::FromArgb(213,245,206))
Draw-MarkStroke 122 ([Drawing.Color]::White)
$buffer=[IO.MemoryStream]::new()
$image.Save($buffer,[Drawing.Imaging.ImageFormat]::Png)
$out=[IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot 'Eleven.ico')))
$out.Write([byte[]]@(0,0,1,0,1,0,0,0,0,0,1,0,32,0))
$out.Write([int]$buffer.Length)
$out.Write([int]22)
$out.Write($buffer.ToArray())
$out.Dispose()
$buffer.Dispose()
$graphics.Dispose()
$image.Dispose()
