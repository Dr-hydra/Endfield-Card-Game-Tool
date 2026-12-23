# SPDX-License-Identifier: AGPL-3.0-only
# Static WPF review only. Optional -Frame is a local image of game A at 02:05.
param([string]$Frame)
$ErrorActionPreference = 'Stop'
$output = Join-Path $PSScriptRoot '../artifacts'
[void][IO.Directory]::CreateDirectory($output)
Add-Type -AssemblyName PresentationFramework

$layout = [IO.File]::ReadAllText((Join-Path $PSScriptRoot 'OverlayPreview.xaml'))
$view = [System.Windows.Markup.XamlReader]::Parse($layout)
$source = Get-Content -LiteralPath (Join-Path $PSScriptRoot '斗地主回放标注.json') -Raw -Encoding utf8
$game = ($source | ConvertFrom-Json).games | Where-Object id -eq 'A'
$names = @{ self='本人'; left='左侧'; right='右侧' }
$ranks = 'BJ','SJ','2','A','K','Q','J','10','9','8','7','6','5','4','3'

# Start outside our hand and deduct only cards played by the two other seats.
$counts = @{}
foreach ($rank in $ranks) { $counts[$rank] = 4 }
$counts.BJ = $counts.SJ = 1
foreach ($rank in $game.selfHandAtStart) { $counts[$rank]-- }

$index = 0
$history = foreach ($eventRow in $game.events) {
    $seconds, $seat, $cards, $remaining = $eventRow
    if ($seconds -gt 125) { break }
    if ($seat -ne 'self' -and $cards -is [array]) {
        foreach ($rank in $cards) { $counts[$rank]-- }
    }
    $index++
    [PSCustomObject]@{
        Index = $index
        Player = $names[$seat]
        Move = if ($cards -is [array]) { $cards -join '  ' } else { '过牌' }
        Passed = $cards -is [string] -and $cards -eq 'pass'
    }
}
$rankCounts = foreach ($rank in $ranks) {
    $label = switch ($rank) { 'BJ' { '大王' } 'SJ' { '小王' } default { $rank } }
    [PSCustomObject]@{ Rank = $label; Count = $counts[$rank] }
}
$view.DataContext = [PSCustomObject]@{
    History = @($history | Sort-Object Index -Descending | Select-Object -First 4)
    Counts = $rankCounts
    Total = ($counts.Values | Measure-Object -Sum).Sum
}

$panel = [Windows.Controls.Grid]::new()
if ($Frame) {
    $back = [Windows.Controls.Image]::new()
    $back.Source = [Windows.Media.Imaging.BitmapImage]::new([Uri](Resolve-Path -LiteralPath $Frame).Path)
    $back.Stretch = 'Fill'
    [void]$panel.Children.Add($back)
}
[void]$panel.Children.Add($view)

foreach ($theme in 'light','dark') {
    if ($theme -eq 'dark') {
        $palette = $view.Child.Resources
        foreach ($key in 'Paper','Ink','Muted','Rule') { $palette[$key] = $palette["Dark$key"] }
    }
    $panel.Measure([Windows.Size]::new(1600, 900))
    $panel.Arrange([Windows.Rect]::new(0, 0, 1600, 900))
    $panel.UpdateLayout()
    $bitmap = [Windows.Media.Imaging.RenderTargetBitmap]::new(1600, 900, 96, 96, [Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($panel)
    $encoder = [Windows.Media.Imaging.PngBitmapEncoder]::new()
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $file = [IO.File]::Create((Join-Path $output "Overlay-$theme.png"))
    try { $encoder.Save($file) } finally { $file.Dispose() }
}
