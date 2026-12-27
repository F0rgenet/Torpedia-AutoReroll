<#
.SYNOPSIS
    Turns a drawn infinity sketch into the mod's button icon: mod\assets\AutoRerollIcon.png.

.DESCRIPTION
    Takes any source image (the AI redraw of the game's Randomize icon lives in assets-src\), reads the shape from
    its brightness, lays it down as pure white with that brightness as the alpha channel - the game's icon buttons
    tint their icons themselves, so the file must be white on transparent - crops to the shape and resizes it
    centred into a 128x128 canvas with a small margin, which is the size of the game's own icon textures.

.EXAMPLE
    scripts\make-icon.ps1 -Source assets-src\infinity-raw.jpg
#>
param(
    [string]$Source,
    [string]$Out,
    [int]$Size = 128,
    # Brightness below Low is fully transparent, above High fully opaque, between the two the shape's edge.
    [double]$Low = 0.30,
    [double]$High = 0.70,
    # Empty rim around the shape, as a share of the canvas.
    [double]$Margin = 0.14
)

Set-StrictMode -Version Latest
$ErrorActionPreference = 'Stop'

$root = Split-Path $PSScriptRoot -Parent
if (-not $Source) { $Source = Join-Path $root 'assets-src\infinity-raw.jpg' }
if (-not $Out) { $Out = Join-Path $root 'mod\assets\AutoRerollIcon.png' }

Add-Type -AssemblyName System.Drawing
$bitmap = [System.Drawing.Bitmap]::FromFile($Source)
try {
    $width = $bitmap.Width
    $height = $bitmap.Height
    $rect = New-Object System.Drawing.Rectangle(0, 0, $width, $height)
    $data = $bitmap.LockBits($rect, [System.Drawing.Imaging.ImageLockMode]::ReadOnly,
        [System.Drawing.Imaging.PixelFormat]::Format32bppArgb)
    $bytes = New-Object byte[] ($width * $height * 4)
    [System.Runtime.InteropServices.Marshal]::Copy($data.Scan0, $bytes, 0, $bytes.Length)
    $bitmap.UnlockBits($data)

    # Bytes are B,G,R,A. The shape's brightness becomes the alpha; the colour becomes white, so that the game's
    # button tints carry it like any of its own icons.
    $minX = $width; $minY = $height; $maxX = -1; $maxY = -1
    for ($y = 0; $y -lt $height; $y++) {
        $row = $y * $width * 4
        for ($x = 0; $x -lt $width; $x++) {
            $i = $row + $x * 4
            $alphaByte = $bytes[$i + 3]
            $cover = if ($alphaByte -eq 255) { 1.0 } else { $alphaByte / 255.0 }
            $brightness = ($bytes[$i + 2] * 0.299 + $bytes[$i + 1] * 0.587 + $bytes[$i] * 0.114) / 255.0 * $cover
            if ($brightness -le $Low) {
                $bytes[$i] = 0; $bytes[$i + 1] = 0; $bytes[$i + 2] = 0; $bytes[$i + 3] = 0
                continue
            }
            $alpha = ($brightness - $Low) / ($High - $Low)
            if ($alpha -gt 1.0) { $alpha = 1.0 }
            $byte = [int][math]::Round($alpha * 255.0)
            $bytes[$i] = $byte; $bytes[$i + 1] = 255; $bytes[$i + 2] = 255; $bytes[$i + 3] = $byte
            if ($alpha -gt 0.05) {
                if ($x -lt $minX) { $minX = $x }
                if ($x -gt $maxX) { $maxX = $x }
                if ($y -lt $minY) { $minY = $y }
                if ($y -gt $maxY) { $maxY = $y }
            }
        }
    }
    if ($maxX -lt 0) {
        throw "No shape found in '$Source' - nothing brighter than the transparency floor."
    }
    Write-Host "Shape runs x $minX..$maxX, y $minY..$maxY of ${width}x${height}."

    # The processed pixels, as a bitmap to draw from.
    $handle = [System.Runtime.InteropServices.GCHandle]::Alloc($bytes, 'Pinned')
    try {
        $pointer = $handle.AddrOfPinnedObject()
        $stride = $width * 4
        $mid = New-Object System.Drawing.Bitmap -ArgumentList $width, $height, $stride,
            ([System.Drawing.Imaging.PixelFormat]::Format32bppArgb), $pointer

        $cropW = $maxX - $minX + 1
        $cropH = $maxY - $minY + 1
        $room = $Size * (1.0 - 2.0 * $Margin)
        $scale = [math]::Min($room / $cropW, $room / $cropH)
        $dstW = [int][math]::Round($cropW * $scale)
        $dstH = [int][math]::Round($cropH * $scale)
        $dstX = [int][math]::Floor(($Size - $dstW) / 2.0)
        $dstY = [int][math]::Floor(($Size - $dstH) / 2.0)

        $canvas = New-Object System.Drawing.Bitmap($Size, $Size)
        $graphics = [System.Drawing.Graphics]::FromImage($canvas)
        try {
            $graphics.InterpolationMode = [System.Drawing.Drawing2D.InterpolationMode]::HighQualityBicubic
            $graphics.SmoothingMode = [System.Drawing.Drawing2D.SmoothingMode]::HighQuality
            $graphics.PixelOffsetMode = [System.Drawing.Drawing2D.PixelOffsetMode]::Half
            $dest = New-Object System.Drawing.Rectangle($dstX, $dstY, $dstW, $dstH)
            $graphics.DrawImage($mid, $dest, $minX, $minY, $cropW, $cropH, [System.Drawing.GraphicsUnit]::Pixel)
        }
        finally {
            $graphics.Dispose()
        }
        $folder = Split-Path $Out -Parent
        if (-not (Test-Path $folder)) {
            New-Item -ItemType Directory -Path $folder | Out-Null
        }
        $canvas.Save($Out, [System.Drawing.Imaging.ImageFormat]::Png)
        Write-Host "Wrote $Out ($dstW x $dstH centred in ${Size}x${Size})."
    }
    finally {
        $handle.Free()
    }
}
finally {
    $bitmap.Dispose()
}
