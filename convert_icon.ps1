
Add-Type -AssemblyName System.Drawing

$src = "src\icon.png"
$dest = "src\app.ico"

$bmp = [System.Drawing.Bitmap]::FromFile($src)
# Resize to standard icon size if needed, usually 256x256 is good for high res
$iconBmp = new-object System.Drawing.Bitmap 256,256
$g = [System.Drawing.Graphics]::FromImage($iconBmp)
$g.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
$g.DrawImage($bmp, 0, 0, 256, 256)
$g.Dispose()

$hicon = $iconBmp.GetHicon()
$icon = [System.Drawing.Icon]::FromHandle($hicon)

$fs = [System.IO.File]::OpenWrite($dest)
$icon.Save($fs)
$fs.Close()
$icon.Dispose()
$iconBmp.Dispose()
$bmp.Dispose()
Write-Host "Converted to ICO"
