using ZXing;
using ZXing.Common;

namespace Vault.Core.Totp;

/// <summary>Que tipo de conteúdo um QR code lido tem, para o formulário saber o que fazer.</summary>
public enum QrContentKind { Unknown, OtpAuth, Migration }

/// <summary>Decodifica QR codes a partir de pixels (sem depender de nenhuma biblioteca de imagem).</summary>
public static class QrReader
{
    /// <summary>
    /// Procura um QR code na imagem e devolve o texto, ou null se não achar.
    /// <paramref name="bgra"/> são os pixels em 4 bytes por ponto (B, G, R, A), linha a linha.
    /// </summary>
    public static string? Decode(byte[] bgra, int width, int height)
    {
        if (width <= 0 || height <= 0 || bgra.Length < width * height * 4) return null;
        var reader = new BarcodeReaderGeneric
        {
            AutoRotate = true,
            Options = new DecodingOptions
            {
                TryHarder = true,
                TryInverted = true,
                PossibleFormats = [BarcodeFormat.QR_CODE],
            },
        };
        var source = new RGBLuminanceSource(bgra, width, height, RGBLuminanceSource.BitmapFormat.BGRA32);
        return reader.Decode(source)?.Text;
    }

    /// <summary>
    /// Procura um QR code num quadro de câmera só com a luminância (plano Y do YUV): <paramref name="y"/> tem
    /// <paramref name="rowStride"/> bytes por linha (pode ser maior que <paramref name="width"/>).
    /// </summary>
    public static string? DecodeLuminance(byte[] y, int width, int height, int rowStride)
    {
        if (width <= 0 || height <= 0 || rowStride < width || y.Length < rowStride * (height - 1) + width) return null;
        var reader = new BarcodeReaderGeneric
        {
            Options = new DecodingOptions { TryHarder = true, PossibleFormats = [BarcodeFormat.QR_CODE] },
        };
        var source = new PlanarYUVLuminanceSource(y, rowStride, height, 0, 0, width, height, false);
        return reader.Decode(source)?.Text;
    }

    public static QrContentKind Classify(string? text)
    {
        if (string.IsNullOrWhiteSpace(text)) return QrContentKind.Unknown;
        if (OtpMigration.IsMigrationUri(text)) return QrContentKind.Migration;
        return text.TrimStart().StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase)
            ? QrContentKind.OtpAuth : QrContentKind.Unknown;
    }
}
