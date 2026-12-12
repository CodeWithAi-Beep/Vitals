Add-Type -AssemblyName System.Drawing

$outDir = "C:\My Data\Projects\Vitals\Assets"
New-Item -ItemType Directory -Force -Path $outDir | Out-Null
$outPath = Join-Path $outDir "vitals.ico"

function New-RoundedRect([single]$x, [single]$y, [single]$w, [single]$h, [single]$r) {
    $path = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $path.AddArc($x, $y, $d, $d, 180, 90)
    $path.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $path.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $path.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $path.CloseFigure()
    return $path
}

$sizes = @(16, 24, 32, 48, 64, 128, 256)
$pngData = New-Object System.Collections.ArrayList

foreach ($s in $sizes) {
    $bmp = New-Object System.Drawing.Bitmap($s, $s, [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)

    $scale = $s / 256.0
    $g.ScaleTransform($scale, $scale)

    $rect = New-Object System.Drawing.RectangleF(6, 6, 244, 244)
    $path = New-RoundedRect 6 6 244 244 58

    $grad = New-Object System.Drawing.Drawing2D.LinearGradientBrush(
        $rect,
        [System.Drawing.Color]::FromArgb(255, 22, 28, 40),
        [System.Drawing.Color]::FromArgb(255, 9, 11, 16),
        90)
    $g.FillPath($grad, $path)

    $border = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 44, 54, 74), 3)
    $g.DrawPath($border, $path)

    $pts = [System.Drawing.PointF[]]@(
        (New-Object System.Drawing.PointF(44, 150)),
        (New-Object System.Drawing.PointF(88, 150)),
        (New-Object System.Drawing.PointF(106, 92)),
        (New-Object System.Drawing.PointF(130, 192)),
        (New-Object System.Drawing.PointF(150, 116)),
        (New-Object System.Drawing.PointF(172, 150)),
        (New-Object System.Drawing.PointF(212, 150))
    )

    $glow = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(50, 64, 224, 190), 30)
    $glow.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $glow.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $glow.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawLines($glow, $pts)

    $line = New-Object System.Drawing.Pen([System.Drawing.Color]::FromArgb(255, 72, 236, 208), 13)
    $line.StartCap = [System.Drawing.Drawing2D.LineCap]::Round
    $line.EndCap = [System.Drawing.Drawing2D.LineCap]::Round
    $line.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $g.DrawLines($line, $pts)

    $g.Dispose()

    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    [void]$pngData.Add($ms.ToArray())
    $ms.Dispose()
    $bmp.Dispose()
}

$fs = New-Object System.IO.MemoryStream
$bw = New-Object System.IO.BinaryWriter($fs)
$bw.Write([uint16]0)
$bw.Write([uint16]1)
$bw.Write([uint16]$sizes.Count)

$offset = 6 + (16 * $sizes.Count)
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]
    $data = $pngData[$i]
    $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim)
    $bw.Write([byte]$dim)
    $bw.Write([byte]0)
    $bw.Write([byte]0)
    $bw.Write([uint16]1)
    $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length)
    $bw.Write([uint32]$offset)
    $offset += $data.Length
}

foreach ($data in $pngData) { $bw.Write($data) }
$bw.Flush()
[System.IO.File]::WriteAllBytes($outPath, $fs.ToArray())
$bw.Dispose(); $fs.Dispose()

Write-Output "Wrote $outPath ($((Get-Item $outPath).Length) bytes)"
