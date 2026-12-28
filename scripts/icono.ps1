$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationFramework, PresentationCore, WindowsBase
$markup = @'
<Canvas xmlns="http://schemas.microsoft.com/winfx/2006/xaml/presentation" Width="64" Height="64">
  <Rectangle RadiusX="18" RadiusY="18" Width="64" Height="64">
    <Rectangle.Fill>
      <LinearGradientBrush StartPoint="0,0" EndPoint="0.65,1">
        <GradientStop Color="#19A98F" Offset="0"/>
        <GradientStop Color="#006B66" Offset="1"/>
      </LinearGradientBrush>
    </Rectangle.Fill>
  </Rectangle>
  <Path Data="M32,15 V35 M23,27 L32,36 L41,27" Stroke="White" StrokeThickness="5.5" StrokeLineJoin="Round" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
  <Path Data="M15,46 C23,39 30,50 39,45 Q43,43 49,43" Stroke="#AAFFDE" StrokeThickness="5" StrokeStartLineCap="Round" StrokeEndLineCap="Round"/>
</Canvas>
'@
$emblem = [Windows.Markup.XamlReader]::Parse($markup)
$emblem.Measure([Windows.Size]::new(64,64))
$emblem.Arrange([Windows.Rect]::new(0,0,64,64))
$sizes = 256,128,96,64,48,32,24,16
$writer = [IO.BinaryWriter]::new([IO.File]::Create((Join-Path $PSScriptRoot '..\src\Brisa\brisa.ico')))
try {
    $writer.Write([uint16]0)
    $writer.Write([uint16]1)
    $writer.Write([uint16]$sizes.Length)
    $offset = 6 + 16 * $sizes.Length
    $pixels = [IO.MemoryStream]::new()
    foreach ($s in $sizes) {
        $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($s,$s,1.5*$s,1.5*$s,[Windows.Media.PixelFormats]::Pbgra32)
        $bitmap.Render($emblem)
        $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
        $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
        $start = $pixels.Length
        $encoder.Save($pixels)
        $writer.Write([byte]($s % 256))
        $writer.Write([byte]($s % 256))
        $writer.Write([uint16]0)
        $writer.Write([uint16]1)
        $writer.Write([uint16]32)
        $writer.Write([uint32]($pixels.Length - $start))
        $writer.Write([uint32]($offset + $start))
    }
    $writer.Write($pixels.ToArray())
    $pixels.Dispose()
} finally {
    $writer.Dispose()
}
