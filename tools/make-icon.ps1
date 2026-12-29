# Draws Tasklark's logo, a crested lark that is a check mark: its body is the short stroke, its raised wing the long one.
# Writes src/Tasklark/Tasklark.ico and docs/logo.svg. src/Tasklark/Ui/Styles.xaml has the same shapes, for the bar.
param([string]$Out = (Join-Path $PSScriptRoot '..\src\Tasklark\Tasklark.ico'), [string]$Svg = (Join-Path $PSScriptRoot '..\docs\logo.svg'), [string]$Preview, [string]$Store)

Add-Type -AssemblyName PresentationCore, WindowsBase

# Each part on a square of 64: its outline, two colors, and from where to where they blend (parts of the outline's box).
$body = 'M5.6,24.6 L12,21 C13.2,17.2 16.3,14.8 20,14.6 C22.6,14.4 25.6,13.4 28.2,11.2 C28.2,14.4 27.4,16.6 26,18.4 C26.8,25.6 28.4,33.4 31.4,40 L27.4,52.6 C18.4,47.4 12.6,38.6 11.9,28 Z'
$wing = 'M32.8,38.6 C39.4,27 48.4,16.6 59.8,9.2 C56,24.6 45.4,41.4 29.2,53 Z'
$feather = 'M59.4,24.6 C56.6,37.4 46.4,49.6 32.4,54 C43.8,46.4 52.6,36.8 59.4,24.6 Z'
$parts = @(
    @($feather, '#D94A2C', '#F6923C', 0, 1, 1, 0),
    @($wing, '#F0921B', '#FFDB73', 0, 1, 1, 0),
    @($body, '#FFC04A', '#FFF1CC', 0, 1, 0.15, 0)
)
$eye = 18.4, 22.8, 1.9
# At 16 and 20 pixels crest, gaps and lower feather would only blur.
$smallParts = , @('M3.8,25.6 L11,20.6 C12.8,15 17.4,12.4 21.6,13.2 C26.8,14.2 28,19 28.6,24.4 C29,28 29.6,31.4 31.2,34.8 C38,24.6 47.4,15.4 59,9 C56.8,26.8 45.2,45.6 27.4,55 C16.6,49.8 10.8,39.6 10.8,28.8 Z', '#F0921B', '#FFDB73', 0, 1, 1, 0)
$smallEye = 19.4, 23.2, 2.9
$tileTop, $tileBottom, $ink = '#1F5A4F', '#0A201C', '#0E2925'

function New-Color([string]$color) { [Windows.Media.ColorConverter]::ConvertFromString($color) }
function New-Blend([string]$from, [string]$to, $x1, $y1, $x2, $y2) {
    New-Object Windows.Media.LinearGradientBrush (New-Color $from), (New-Color $to), (New-Object Windows.Point $x1, $y1), (New-Object Windows.Point $x2, $y2)
}

function New-Png([int]$size) {
    $visual = New-Object Windows.Media.DrawingVisual
    $dc = $visual.RenderOpen()
    $dc.PushTransform((New-Object Windows.Media.ScaleTransform ($size / 64), ($size / 64)))
    $dc.DrawRoundedRectangle((New-Blend $tileTop $tileBottom 0.2 0 0.8 1), $null, (New-Object Windows.Rect 1, 1, 62, 62), 15, 15)
    $shapes, $dot = if ($size -le 20) { $smallParts, $smallEye } else { $parts, $eye }
    foreach ($p in $shapes) { $dc.DrawGeometry((New-Blend $p[1] $p[2] $p[3] $p[4] $p[5] $p[6]), $null, [Windows.Media.Geometry]::Parse($p[0])) }
    $dc.DrawEllipse((New-Object Windows.Media.SolidColorBrush (New-Color $ink)), $null, (New-Object Windows.Point $dot[0], $dot[1]), $dot[2], $dot[2])
    $dc.Pop()
    $dc.Close()
    $bitmap = New-Object Windows.Media.Imaging.RenderTargetBitmap $size, $size, 96, 96, ([Windows.Media.PixelFormats]::Pbgra32)
    $bitmap.Render($visual)
    $encoder = New-Object Windows.Media.Imaging.PngBitmapEncoder
    $encoder.Frames.Add([Windows.Media.Imaging.BitmapFrame]::Create($bitmap))
    $stream = New-Object IO.MemoryStream
    $encoder.Save($stream)
    , $stream.ToArray()
}

# -Store writes only the pictures of the Microsoft Store package into that folder, each in the sizes Windows asks for.
if ($Store) {
    foreach ($scale in 100, 125, 150, 200, 400) {
        foreach ($logo in @('Square150x150Logo', 150), @('Square44x44Logo', 44), @('StoreLogo', 50)) {
            [IO.File]::WriteAllBytes((Join-Path $Store "$($logo[0]).scale-$scale.png"), (New-Png ([int][Math]::Round($logo[1] * $scale / 100))))
        }
    }
    foreach ($size in 16, 20, 24, 32, 48, 64, 256) {
        $png = New-Png $size
        # On the taskbar the logo stands without a plate behind it, in light and in dark mode.
        foreach ($form in '', '_altform-unplated', '_altform-lightunplated') { [IO.File]::WriteAllBytes((Join-Path $Store "Square44x44Logo.targetsize-$size$form.png"), $png) }
    }
    return
}

$sizes = 16, 20, 24, 32, 40, 48, 64, 128, 256
$images = @{}
foreach ($s in $sizes) { $images[$s] = New-Png $s }

$file = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $file
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($s in $sizes) {
    $w.Write([byte]($s % 256)); $w.Write([byte]($s % 256)); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$images[$s].Length); $w.Write([uint32]$offset)
    $offset += $images[$s].Length
}
foreach ($s in $sizes) { $w.Write([byte[]]$images[$s]) }
[IO.File]::WriteAllBytes([IO.Path]::GetFullPath($Out), $file.ToArray())
if ($Preview) { [IO.File]::WriteAllBytes($Preview, $images[256]); [IO.File]::WriteAllBytes($Preview + '.16.png', $images[16]) }

function New-SvgBlend($id, $p) { "<linearGradient id=""$id"" x1=""$($p[3])"" y1=""$($p[4])"" x2=""$($p[5])"" y2=""$($p[6])""><stop stop-color=""$($p[1])""/><stop offset=""1"" stop-color=""$($p[2])""/></linearGradient>" }
$lines = @('<svg xmlns="http://www.w3.org/2000/svg" viewBox="0 0 64 64" role="img" aria-label="Tasklark">', '<defs>', (New-SvgBlend 'tile' @('', $tileTop, $tileBottom, 0.2, 0, 0.8, 1)))
$lines += 0..2 | ForEach-Object { New-SvgBlend "part$_" $parts[$_] }
$lines += '</defs>', '<rect x="1" y="1" width="62" height="62" rx="15" fill="url(#tile)"/>'
$lines += 0..2 | ForEach-Object { "<path fill=""url(#part$_)"" d=""$($parts[$_][0])""/>" }
$lines += "<circle cx=""$($eye[0])"" cy=""$($eye[1])"" r=""$($eye[2])"" fill=""$ink""/>", '</svg>'
$svgPath = [IO.Path]::GetFullPath($Svg)
[IO.Directory]::CreateDirectory([IO.Path]::GetDirectoryName($svgPath)) | Out-Null
[IO.File]::WriteAllText($svgPath, (($lines -join "`n") + "`n"))
"$([IO.Path]::GetFullPath($Out)): $($file.Length) bytes, $svgPath"
