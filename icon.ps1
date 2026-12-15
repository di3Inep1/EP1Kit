Add-Type -AssemblyName System.Drawing
$buffer=[System.IO.MemoryStream]::new()
$writer=[System.IO.BinaryWriter]::new($buffer)
$sizes=@(16,24,32,48,64,128,256)
$writer.Write([uint16]0)
$writer.Write([uint16]1)
$writer.Write([uint16]$sizes.Length)
$data=@()
$offset=6+16*$sizes.Length
foreach($size in $sizes) {
  $bitmap=[System.Drawing.Bitmap]::new($size,$size)
  $g=[System.Drawing.Graphics]::FromImage($bitmap)
  $g.SmoothingMode=[System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
  $g.ScaleTransform($size/64.0,$size/64.0)
  $path=[System.Drawing.Drawing2D.GraphicsPath]::new()
  $path.AddArc(1,1,26,26,180,90); $path.AddArc(37,1,26,26,270,90); $path.AddArc(37,37,26,26,0,90); $path.AddArc(1,37,26,26,90,90); $path.CloseFigure()
  $g.FillPath([System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml('#11273B')),$path)
  function Add-StackPolygon($coords,$col){
    $points=for($k=0;$k -lt $coords.Length;$k+=2){ [System.Drawing.PointF]::new($coords[$k],$coords[$k+1]) }
    $br=[System.Drawing.SolidBrush]::new([System.Drawing.ColorTranslator]::FromHtml($col))
    $g.FillPolygon($br,[System.Drawing.PointF[]]$points)
    $br.Dispose()
  }
  Add-StackPolygon @(9,41,16,37,32,45,48,37,55,41,32,53) '#0DB09C'
  Add-StackPolygon @(9,31,16,27,32,35,48,27,55,31,32,43) '#34D6BA'
  Add-StackPolygon @(9,21,32,10,55,21,32,33) '#74F2D7'
  $stream=[System.IO.MemoryStream]::new()
  $bitmap.Save($stream,[System.Drawing.Imaging.ImageFormat]::Png)
  $array=$stream.ToArray()
  $writer.Write([byte]($size%256));$writer.Write([byte]($size%256));$writer.Write([uint16]0);$writer.Write([uint16]1);$writer.Write([uint16]32)
  $writer.Write([uint32]$array.Length)
  $writer.Write([uint32]$offset)
  $offset+=$array.Length
  $data+=,($array)
  $g.Dispose();$bitmap.Dispose();$stream.Dispose()
}
foreach($a in $data){ $writer.Write([byte[]]$a) }
[System.IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'EP1Kit\EP1Kit.ico'),$buffer.ToArray())
$writer.Dispose()

