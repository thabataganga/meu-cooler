param($ico, $png)
Add-Type -AssemblyName System.Drawing
$images = foreach ($n in 16, 20, 24, 32, 40, 48, 64, 256) {
    $b = New-Object Drawing.Bitmap $n, $n
    $g = [Drawing.Graphics]::FromImage($b)
    $g.SmoothingMode = 'AntiAlias'
    $s = $n / 256
    $g.ScaleTransform($s, $s)
    $dark = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(10, 13, 16))
    $teal = New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(0, 196, 204))
    $g.FillEllipse($dark, 2, 2, 252, 252)
    $g.DrawEllipse((New-Object Drawing.Pen $teal, 14), 11, 11, 234, 234)
    $g.TranslateTransform(128, 128)
    foreach ($i in 0..4) {
        $p = New-Object Drawing.Drawing2D.GraphicsPath
        $p.AddBezier(8, -20, 0, -70, 30, -108, 72, -76)
        $p.AddBezier(72, -76, 46, -68, 36, -40, 24, -8)
        $p.CloseFigure()
        $g.FillPath($teal, $p)
        $g.RotateTransform(72)
    }
    $g.FillEllipse($teal, -30, -30, 60, 60)
    $g.FillEllipse($dark, -13, -13, 26, 26)
    $g.Dispose()
    if ($n -eq 256) { $b.Save($png) }
    $m = New-Object IO.MemoryStream
    $b.Save($m, [Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{ Size = $n; Bytes = $m.ToArray() }
}
$w = New-Object IO.BinaryWriter ([IO.File]::Create($ico))
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($i in $images) {
    $d = [byte]($i.Size % 256)
    $w.Write($d); $w.Write($d); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$i.Bytes.Length); $w.Write([uint32]$offset)
    $offset += $i.Bytes.Length
}
foreach ($i in $images) { $w.Write([byte[]]$i.Bytes) }
$w.Close()
