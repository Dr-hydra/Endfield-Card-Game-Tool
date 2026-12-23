# SPDX-License-Identifier: AGPL-3.0-only
# Regenerates the native Shell/UAC icon from the application's own spade.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$source = Join-Path $PSScriptRoot '..\src\Endfield.CardGame'
[xml]$theme = Get-Content -LiteralPath "$source\Theme.xaml" -Raw -Encoding UTF8
$geometry = $theme.SelectSingleNode("//*[local-name()='Geometry' and @*[local-name()='Key']='Suit']")
$spade = [Windows.Media.Geometry]::Parse($geometry.InnerText)
$card = [Windows.Media.Geometry]::Parse('M8,4 H112 V101 L89,124 H8Z')
$ink = [Windows.Media.BrushConverter]::new().ConvertFromString('#191A1D')
$accent = [Windows.Media.BrushConverter]::new().ConvertFromString('#FFF200')
$sizes = @(16,20,24,32,40,48,64,96,128,256)
$images = [Collections.Generic.List[byte[]]]::new()
foreach ($size in $sizes) {
    $visual = [Windows.Media.DrawingVisual]::new()
    $context = $visual.RenderOpen()
    $context.PushTransform([Windows.Media.ScaleTransform]::new($size/128,$size/128))
    $context.DrawGeometry($accent,[Windows.Media.Pen]::new($ink,6),$card)
    $context.PushTransform([Windows.Media.TranslateTransform]::new(24,22))
    $context.PushTransform([Windows.Media.ScaleTransform]::new(.72,.72))
    $context.DrawGeometry($ink,$null,$spade)
    $context.Close()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new($size,$size,96,96,[Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = [IO.MemoryStream]::new()
    $encoder.Save($stream)
    $images.Add($stream.ToArray())
    $stream.Dispose()
}
$writer = [IO.BinaryWriter]::new([IO.File]::Create("$source\Cards.ico"))
try {
    $writer.Write([int16]0)
    $writer.Write([int16]1)
    $writer.Write([int16]$sizes.Count)
    $offset = 6 + 16*$sizes.Count
    for ($i=0; $i -lt $sizes.Count; $i++) {
        $writer.Write([byte]($sizes[$i] % 256))
        $writer.Write([byte]($sizes[$i] % 256))
        $writer.Write([int16]0)
        $writer.Write([int16]1)
        $writer.Write([int16]32)
        $writer.Write([int]$images[$i].Length)
        $writer.Write([int]$offset)
        $offset += $images[$i].Length
    }
    foreach ($bytes in $images) { $writer.Write([byte[]]$bytes) }
} finally { $writer.Dispose() }
