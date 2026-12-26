using System;
using System.IO;
using System.Runtime.InteropServices;
using Avalonia;
using Avalonia.Media;
using Avalonia.Media.Imaging;
using Avalonia.Platform;
using Vault.Core.Totp;

namespace Kavra.Services;

/// <summary>Lê o QR code de um arquivo de imagem (PNG, JPEG, BMP, WebP...), usando o decodificador do Avalonia.</summary>
public static class QrImage
{
    /// <summary>Texto do QR code da imagem, ou null se a imagem não tem QR legível.</summary>
    /// <exception cref="InvalidDataException">Os bytes não são uma imagem.</exception>
    public static string? Decode(byte[] imageBytes)
    {
        try { return DecodeBgra(WriteableBitmap.Decode(new MemoryStream(imageBytes, writable: false))); }
        catch (ArgumentException) // formato de pixel que o framebuffer não expõe (ex.: PNG de 1 bit/cinza, comum em geradores de QR)
        {
            return DecodeViaRender(imageBytes);
        }
        catch (Exception ex) when (ex is InvalidOperationException or NotSupportedException or IOException)
        {
            throw new InvalidDataException("O arquivo não é uma imagem que o app consiga abrir.", ex);
        }
    }

    private static string? DecodeBgra(WriteableBitmap bmp)
    {
        using (bmp)
        using (var fb = bmp.Lock())
        {
            if (fb.Format != PixelFormat.Bgra8888 && fb.Format != PixelFormat.Rgba8888)
                throw new ArgumentException("Formato de pixel sem 4 bytes por ponto."); // cai no redesenho (DecodeViaRender)
            int w = fb.Size.Width, h = fb.Size.Height;
            var pixels = new byte[w * h * 4];
            for (int y = 0; y < h; y++) // copia linha a linha: o stride do framebuffer pode ter sobra
                Marshal.Copy(fb.Address + y * fb.RowBytes, pixels, y * w * 4, w * 4);
            // O Avalonia entrega BGRA ou RGBA: o QR é preto e branco, a troca de R e B quase não muda a luminância.
            return QrReader.Decode(pixels, w, h);
        }
    }

    /// <summary>Redesenha a imagem num bitmap de destino BGRA (que sempre expõe os pixels) e relê.</summary>
    private static string? DecodeViaRender(byte[] imageBytes)
    {
        try
        {
            using var src = new Bitmap(new MemoryStream(imageBytes, writable: false));
            using var target = new RenderTargetBitmap(src.PixelSize, new Vector(96, 96));
            using (var ctx = target.CreateDrawingContext())
            {
                ctx.FillRectangle(Brushes.White, new Rect(src.Size));
                ctx.DrawImage(src, new Rect(src.Size));
            }
            using var png = new MemoryStream();
            target.Save(png);
            png.Position = 0;
            return DecodeBgra(WriteableBitmap.Decode(png));
        }
        catch (Exception ex) when (ex is ArgumentException or InvalidOperationException or NotSupportedException or IOException)
        {
            throw new InvalidDataException("O arquivo não é uma imagem que o app consiga abrir.", ex);
        }
    }
}
