# Generates assets/icons: dashboard.png (256), app-256.png, app.ico (16..256).
# Design: rounded blue square, white monitor frame, white VR goggles in front.
param([string]$OutDir = "$PSScriptRoot\..\assets\icons")
Add-Type -AssemblyName System.Drawing
New-Item -ItemType Directory -Force $OutDir | Out-Null

function New-RoundedPath([float]$x, [float]$y, [float]$w, [float]$h, [float]$r) {
    $p = New-Object System.Drawing.Drawing2D.GraphicsPath
    $d = $r * 2
    $p.AddArc($x, $y, $d, $d, 180, 90)
    $p.AddArc($x + $w - $d, $y, $d, $d, 270, 90)
    $p.AddArc($x + $w - $d, $y + $h - $d, $d, $d, 0, 90)
    $p.AddArc($x, $y + $h - $d, $d, $d, 90, 90)
    $p.CloseFigure()
    return $p
}

function Draw-Icon([int]$size) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size, ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::AntiAlias
    $g.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::HighQuality
    $g.Clear([System.Drawing.Color]::Transparent)
    $s = $size / 256.0

    # background: rounded square, blue gradient
    $bgRect = New-Object System.Drawing.RectangleF 0, 0, $size, $size
    $bg = New-Object System.Drawing.Drawing2D.LinearGradientBrush $bgRect, ([System.Drawing.Color]::FromArgb(255, 66, 140, 250)), ([System.Drawing.Color]::FromArgb(255, 29, 78, 216)), 90
    $bgPath = New-RoundedPath 0 0 $size $size (56 * $s)
    $g.FillPath($bg, $bgPath)

    $white = [System.Drawing.Color]::FromArgb(255, 255, 255, 255)
    $blueDark = [System.Drawing.Color]::FromArgb(255, 23, 61, 170)

    # monitor frame (upper part), thick white stroke
    $stroke = [Math]::Max(1.5, 22 * $s)
    $pen = New-Object System.Drawing.Pen $white, $stroke
    $pen.LineJoin = [System.Drawing.Drawing2D.LineJoin]::Round
    $mon = New-RoundedPath (40 * $s) (34 * $s) (176 * $s) (112 * $s) (14 * $s)
    $g.DrawPath($pen, $mon)
    # stand
    $g.FillRectangle((New-Object System.Drawing.SolidBrush $white), (116 * $s), (150 * $s), (24 * $s), (18 * $s))
    $g.FillPath((New-Object System.Drawing.SolidBrush $white), (New-RoundedPath (80 * $s) (166 * $s) (96 * $s) (16 * $s) (8 * $s)))

    # goggles in front, white body
    $gx = 52 * $s; $gy = 118 * $s; $gw = 152 * $s; $gh = 84 * $s
    $body = New-RoundedPath $gx $gy $gw $gh (28 * $s)
    # nose notch
    $notch = New-Object System.Drawing.Drawing2D.GraphicsPath
    $notch.AddEllipse(($gx + $gw / 2 - 22 * $s), ($gy + $gh - 32 * $s), (44 * $s), (48 * $s))
    $region = New-Object System.Drawing.Region $body
    $region.Exclude($notch)
    # outline so it separates from the frame
    $halo = [Math]::Max(1, 10 * $s)
    $g.FillRegion((New-Object System.Drawing.SolidBrush $blueDark), (New-Object System.Drawing.Region (New-RoundedPath ($gx - $halo) ($gy - $halo) ($gw + 2 * $halo) ($gh + 2 * $halo) (34 * $s))))
    $g.FillRegion((New-Object System.Drawing.SolidBrush $white), $region)
    # lenses
    $lens = New-Object System.Drawing.SolidBrush $blueDark
    $lw = 46 * $s; $lh = 38 * $s
    $g.FillEllipse($lens, ($gx + 22 * $s), ($gy + 20 * $s), $lw, $lh)
    $g.FillEllipse($lens, ($gx + $gw - 22 * $s - $lw), ($gy + 20 * $s), $lw, $lh)

    $g.Dispose()
    return $bmp
}

function Save-Png($bmp, $path) { $bmp.Save($path, [System.Drawing.Imaging.ImageFormat]::Png) }

$big = Draw-Icon 256
Save-Png $big (Join-Path $OutDir "dashboard.png")
Save-Png $big (Join-Path $OutDir "app-256.png")

# ico with png entries, small sizes drawn natively
$sizes = 16, 24, 32, 48, 64, 128, 256
$blobs = @()
foreach ($sz in $sizes) {
    $b = Draw-Icon $sz
    $ms = New-Object System.IO.MemoryStream
    $b.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $blobs += ,@($sz, $ms.ToArray())
    Save-Png $b (Join-Path $OutDir ("preview-" + $sz + ".png"))
    $b.Dispose()
}
$fs = [System.IO.File]::Create((Join-Path $OutDir "app.ico"))
$bw = New-Object System.IO.BinaryWriter $fs
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
foreach ($e in $blobs) {
    $sz = $e[0]; $data = $e[1]
    $dim = if ($sz -ge 256) { 0 } else { $sz }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32)
    $bw.Write([uint32]$data.Length); $bw.Write([uint32]$offset)
    $offset += $data.Length
}
foreach ($e in $blobs) { $bw.Write($e[1]) }
$bw.Flush(); $fs.Close()
Write-Output "icons written to $OutDir"
