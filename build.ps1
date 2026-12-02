# Builds CursorBorder.exe (and its icon) with the compiler that ships with Windows.
$ErrorActionPreference = 'Stop'
Set-Location $PSScriptRoot
. .\CursorBorder.ps1 -LoadOnly

# Icon: the tray artwork on a dark rounded tile, stored as PNG images inside the .ico
$images = foreach ($size in 16, 20, 24, 32, 48, 64, 256) {
    $bmp = New-Object Drawing.Bitmap $size, $size
    $g = [Drawing.Graphics]::FromImage($bmp)
    $g.SmoothingMode = 'AntiAlias'
    $k = $size / 16
    $path = New-Object Drawing.Drawing2D.GraphicsPath
    $path.AddArc(1 * $k, 1.5 * $k, 4 * $k, 4 * $k, 180, 90)
    $path.AddArc(11 * $k, 1.5 * $k, 4 * $k, 4 * $k, 270, 90)
    $path.AddArc(11 * $k, 10.5 * $k, 4 * $k, 4 * $k, 0, 90)
    $path.AddArc(1 * $k, 10.5 * $k, 4 * $k, 4 * $k, 90, 90)
    $path.CloseFigure()
    $g.FillPath((New-Object Drawing.SolidBrush ([Drawing.Color]::FromArgb(32, 32, 32))), $path)
    $g.DrawImage([App]::DrawIcon($size, $false), 0, 0, $size, $size)
    $g.Dispose()
    $ms = New-Object IO.MemoryStream
    $bmp.Save($ms, [Drawing.Imaging.ImageFormat]::Png)
    [pscustomobject]@{ Size = $size; Bytes = $ms.ToArray() }
}
$out = New-Object IO.MemoryStream
$w = New-Object IO.BinaryWriter $out
$w.Write([uint16]0); $w.Write([uint16]1); $w.Write([uint16]$images.Count)
$offset = 6 + 16 * $images.Count
foreach ($i in $images) {
    $w.Write([byte]($i.Size % 256)); $w.Write([byte]($i.Size % 256)); $w.Write([uint16]0)
    $w.Write([uint16]1); $w.Write([uint16]32); $w.Write([uint32]$i.Bytes.Length); $w.Write([uint32]$offset)
    $offset += $i.Bytes.Length
}
foreach ($i in $images) { $w.Write([byte[]]$i.Bytes) }
$w.Flush()
[IO.File]::WriteAllBytes((Join-Path $PSScriptRoot 'CursorBorder.ico'), $out.ToArray())

$fw = [Runtime.InteropServices.RuntimeEnvironment]::GetRuntimeDirectory()
& (Join-Path $fw 'csc.exe') /nologo /target:winexe /optimize+ /out:CursorBorder.exe `
    /win32icon:CursorBorder.ico /win32manifest:app.manifest /resource:Panel.xaml,Panel.xaml "/lib:$fw,$(Join-Path $fw 'WPF')" `
    /r:System.dll /r:System.Core.dll /r:System.Drawing.dll /r:System.Windows.Forms.dll /r:System.Xaml.dll `
    /r:WindowsBase.dll /r:PresentationCore.dll /r:PresentationFramework.dll /r:UIAutomationTypes.dll `
    Program.cs CursorBorder.cs
if ($LASTEXITCODE) { throw 'Build failed' }
Get-Item CursorBorder.exe
