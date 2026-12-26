using System.Buffers.Binary;

namespace Vault.Core.Icons;

/// <summary>
/// Lê o índice de um arquivo .ico (só formato de imagem, sem criptografia) para achar a melhor imagem embutida.
/// Cada entrada do ICO guarda um PNG completo ou um BMP sem cabeçalho de arquivo.
/// </summary>
public static class IcoReader
{
    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>Tamanho máximo preferido de uma imagem do ícone do site (acima disso só se não houver outra).</summary>
    public const int PreferredMaxSize = 256;

    public static bool IsIco(ReadOnlySpan<byte> data) =>
        data.Length >= 6 && data[0] == 0 && data[1] == 0 && data[2] == 1 && data[3] == 0 && data[4] + (data[5] << 8) > 0;

    /// <summary>
    /// PNG da melhor entrada (a maior até 256 px) quando ela é PNG; null se o ICO é inválido ou a melhor entrada é BMP
    /// (nesse caso o arquivo inteiro é entregue ao decodificador de imagens).
    /// </summary>
    public static byte[]? ExtractBestPng(byte[] data)
    {
        if (!IsIco(data)) return null;
        int count = BinaryPrimitives.ReadUInt16LittleEndian(data.AsSpan(4, 2));
        (int Size, int Offset, int Length)? best = null;
        for (int i = 0; i < count; i++)
        {
            int at = 6 + i * 16;
            if (at + 16 > data.Length) break;
            int w = data[at] == 0 ? 256 : data[at];
            int h = data[at + 1] == 0 ? 256 : data[at + 1];
            int length = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 8, 4)), int.MaxValue);
            int offset = (int)Math.Min(BinaryPrimitives.ReadUInt32LittleEndian(data.AsSpan(at + 12, 4)), int.MaxValue);
            if (offset < 0 || length <= 0 || offset > data.Length - length) continue;
            if (length < PngSignature.Length || !data.AsSpan(offset, PngSignature.Length).SequenceEqual(PngSignature)) continue;
            int size = Math.Max(w, h);
            if (best is null || size > best.Value.Size) best = (size, offset, length);
        }
        return best is { } b ? data.AsSpan(b.Offset, b.Length).ToArray() : null;
    }
}
