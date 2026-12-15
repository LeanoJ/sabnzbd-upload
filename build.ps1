# Creates the icon and SABnzbd-Upload.exe with the .NET Framework compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName System.Drawing

$ico = Join-Path $PSScriptRoot 'nzb.ico'
$images = foreach ($size in 16, 32, 48, 256) {
    $bmp = New-Object System.Drawing.Bitmap $size, $size
    $g = [System.Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $s = $size / 32.0
    $back = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 38, 50, 56))
    $front = New-Object System.Drawing.SolidBrush ([System.Drawing.Color]::FromArgb(255, 255, 193, 7))
    $g.FillEllipse($back, 0, 0, $size - 1, $size - 1)
    $arrow = [System.Drawing.PointF[]]@(
        foreach ($p in (13, 6), (19, 6), (19, 14), (25, 14), (16, 22), (7, 14), (13, 14)) {
            New-Object System.Drawing.PointF ($p[0] * $s), ($p[1] * $s)
        })
    $g.FillPolygon($front, $arrow)
    $g.FillRectangle($front, [single](9 * $s), [single](24 * $s), [single](14 * $s), [single](2.5 * $s))
    $g.Dispose()
    $ms = New-Object System.IO.MemoryStream
    $bmp.Save($ms, [System.Drawing.Imaging.ImageFormat]::Png)
    $bmp.Dispose()
    [pscustomobject]@{ Size = $size; Bytes = $ms.ToArray() }
}
$out = New-Object System.IO.MemoryStream
$w = New-Object System.IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($i in $images) {
    $dim = [byte]($i.Size % 256)
    $w.Write($dim); $w.Write($dim); $w.Write([byte]0); $w.Write([byte]0)
    $w.Write([uint16]1); $w.Write([uint16]32)
    $w.Write([uint32]$i.Bytes.Length); $w.Write([uint32]$offset)
    $offset += $i.Bytes.Length
}
foreach ($i in $images) { $w.Write([byte[]]$i.Bytes) }
[System.IO.File]::WriteAllBytes($ico, $out.ToArray())

$csc = Join-Path $env:WINDIR 'Microsoft.NET\Framework64\v4.0.30319\csc.exe'
& $csc /nologo /target:winexe /optimize+ /codepage:65001 "/win32icon:$ico" `
    "/out:$(Join-Path $PSScriptRoot 'SABnzbd-Upload.exe')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Security.dll /r:System.Web.Extensions.dll `
    (Join-Path $PSScriptRoot 'SabUpload.cs') (Join-Path $PSScriptRoot 'Widget.cs') (Join-Path $PSScriptRoot 'Strings.cs') (Join-Path $PSScriptRoot 'Rules.cs')
if ($LASTEXITCODE -ne 0) { throw "Compiler error ($LASTEXITCODE)" }
'Built: SABnzbd-Upload.exe'
