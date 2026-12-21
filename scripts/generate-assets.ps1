# Keldoryx Shell Menu marka varlıklarını kaynak görsellerden üretir.
#   packaging/Assets/source/logo.webp     -> uygulama logosu (logo.png ve tüm MSIX logoları: Square150x150Logo, Square44x44Logo, StoreLogo)
#   packaging/Assets/source/app-icon.webp -> yalnızca exe/DLL simgesi (keldoryx.ico, app-icon.png)
# Kaynaklar şeffaf (alfa kanallı) PNG/WebP; görsel kendi alfa sınırlarına kırpılıp kareye ortalanır.
# Görüntü işleme saf bayt dizileri üzerinde yapılır; WIC (WPF) yalnızca WebP okuma ve PNG yazma için kullanılır.
# Kullanım: pwsh scripts/generate-assets.ps1
$ErrorActionPreference = 'Stop'
Add-Type -AssemblyName PresentationCore, WindowsBase
$assets = (Resolve-Path (Join-Path $PSScriptRoot '..\packaging\Assets')).Path
$source = Join-Path $assets 'source'

if (-not ('Keldoryx.AssetTools2' -as [type])) {
    Add-Type -TypeDefinition @'
using System;

namespace Keldoryx {
public sealed class Img { public int W, H; public byte[] Px; public Img(int w, int h) { W = w; H = h; Px = new byte[w * h * 4]; } }

public static class AssetTools2 {
    static byte Clamp(double v) { return (byte)Math.Max(0, Math.Min(255, Math.Round(v))); }

    // İçeriğin sınırlarına kırpar ve kenar boşluklu şeffaf kareye ortalar.
    public static Img CropToSquare(Img img, int minAlpha, double margin) {
        int w = img.W, h = img.H; byte[] px = img.Px;
        int l = w, t = h, r = -1, btm = -1;
        for (int y = 0; y < h; y++) for (int x = 0; x < w; x++)
            if (px[(y * w + x) * 4 + 3] > minAlpha) { if (x < l) l = x; if (x > r) r = x; if (y < t) t = y; if (y > btm) btm = y; }
        if (r < 0) return img;
        int cw = r - l + 1, ch = btm - t + 1;
        int side = (int)Math.Ceiling(Math.Max(cw, ch) * (1 + 2 * margin));
        var dst = new Img(side, side);
        int ox = (side - cw) / 2, oy = (side - ch) / 2;
        for (int y = 0; y < ch; y++)
            Buffer.BlockCopy(px, ((t + y) * w + l) * 4, dst.Px, ((oy + y) * side + ox) * 4, cw * 4);
        return dst;
    }

    // Alan ortalamalı (premultiplied alpha) küçültme: ikon boyutlarında keskin ve halesiz sonuç verir.
    public static Img Resize(Img src, int size) {
        var dst = new Img(size, size);
        double scale = (double)src.W / size;
        for (int dy = 0; dy < size; dy++) {
            double sy0 = dy * scale, sy1 = sy0 + scale;
            for (int dx = 0; dx < size; dx++) {
                double sx0 = dx * scale, sx1 = sx0 + scale;
                double sb = 0, sg = 0, sr = 0, sa = 0, area = 0;
                for (int sy = (int)sy0; sy < Math.Min(src.H, (int)Math.Ceiling(sy1)); sy++) {
                    double wy = Math.Min(sy + 1, sy1) - Math.Max(sy, sy0);
                    for (int sx = (int)sx0; sx < Math.Min(src.W, (int)Math.Ceiling(sx1)); sx++) {
                        double wgt = wy * (Math.Min(sx + 1, sx1) - Math.Max(sx, sx0));
                        int o = (sy * src.W + sx) * 4;
                        double a = src.Px[o + 3] / 255.0;
                        sb += src.Px[o] * a * wgt; sg += src.Px[o + 1] * a * wgt; sr += src.Px[o + 2] * a * wgt;
                        sa += a * wgt; area += wgt;
                    }
                }
                int d = (dy * size + dx) * 4;
                if (sa > 0) {
                    dst.Px[d] = Clamp(sb / sa); dst.Px[d + 1] = Clamp(sg / sa); dst.Px[d + 2] = Clamp(sr / sa);
                    dst.Px[d + 3] = Clamp(sa / area * 255);
                }
            }
        }
        return dst;
    }
}
}
'@
}

function Read-Image([string]$file) {
    $dec = [System.Windows.Media.Imaging.BitmapDecoder]::Create([Uri]$file, 'None', 'OnLoad')
    $frame = [System.Windows.Media.Imaging.FormatConvertedBitmap]::new($dec.Frames[0], [System.Windows.Media.PixelFormats]::Bgra32, $null, 0)
    $img = [Keldoryx.Img]::new($frame.PixelWidth, $frame.PixelHeight)
    $frame.CopyPixels($img.Px, $img.W * 4, 0)
    $img
}

function Get-PngBytes([Keldoryx.Img]$img) {
    $bs = [System.Windows.Media.Imaging.BitmapSource]::Create($img.W, $img.H, 96, 96, [System.Windows.Media.PixelFormats]::Bgra32, $null, $img.Px, $img.W * 4)
    $enc = [System.Windows.Media.Imaging.PngBitmapEncoder]::new()
    $enc.Frames.Add([System.Windows.Media.Imaging.BitmapFrame]::Create($bs))
    $ms = [System.IO.MemoryStream]::new(); $enc.Save($ms); , $ms.ToArray()
}

function Save-Png([Keldoryx.Img]$img, [int]$size, [string]$name) {
    [IO.File]::WriteAllBytes((Join-Path $assets $name), (Get-PngBytes ([Keldoryx.AssetTools2]::Resize($img, $size))))
}

function Get-Prepared([string]$file, [double]$margin) {
    $img = Read-Image $file
    [Keldoryx.AssetTools2]::CropToSquare($img, 12, $margin)
}

$logo = Get-Prepared (Join-Path $source 'logo.webp') 0.03
$icon = Get-Prepared (Join-Path $source 'app-icon.webp') 0.02

Save-Png $logo 512 'logo.png'
Save-Png $logo 150 'Square150x150Logo.png'
Save-Png $icon 256 'app-icon.png'
Save-Png $logo 44 'Square44x44Logo.png'
Save-Png $logo 50 'StoreLogo.png'

# ICO (PNG sıkıştırmalı girdiler)
$sizes = 16, 20, 24, 32, 40, 48, 64, 96, 256
$pngs = foreach ($s in $sizes) { , (Get-PngBytes ([Keldoryx.AssetTools2]::Resize($icon, $s))) }
$fs = [System.IO.File]::Create((Join-Path $assets 'keldoryx.ico'))
$bw = [System.IO.BinaryWriter]::new($fs)
$bw.Write([uint16]0); $bw.Write([uint16]1); $bw.Write([uint16]$sizes.Count)
$offset = 6 + 16 * $sizes.Count
for ($i = 0; $i -lt $sizes.Count; $i++) {
    $s = $sizes[$i]; $dim = if ($s -ge 256) { 0 } else { $s }
    $bw.Write([byte]$dim); $bw.Write([byte]$dim); $bw.Write([byte]0); $bw.Write([byte]0)
    $bw.Write([uint16]1); $bw.Write([uint16]32); $bw.Write([uint32]$pngs[$i].Length); $bw.Write([uint32]$offset)
    $offset += $pngs[$i].Length
}
foreach ($p in $pngs) { $bw.Write($p) }
$bw.Dispose()
Write-Host "Varlıklar üretildi: $assets"
