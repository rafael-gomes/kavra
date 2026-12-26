using System.Drawing;
using System.Globalization;
using KeePassLib;
using KeePassLib.Utility;

namespace Vault.Core;

/// <summary>
/// Ícones e cores, no formato do próprio KDBX (o KeePass, o KeePassXC e o KeePassium leem os mesmos campos):
/// <list type="bullet">
/// <item><c>IconId</c>: um dos 69 ícones padrão (<see cref="PwIcon"/>); cada app desenha a sua versão.</item>
/// <item><c>CustomIconUuid</c>: PNG guardado dentro do banco (<see cref="PwDatabase.CustomIcons"/>).</item>
/// <item>Cor da entrada: <c>BackgroundColor</c>. Cor do grupo: não existe no formato; fica no <c>CustomData</c> do grupo
/// (<see cref="GroupColorKey"/>), que só o KDBX 4 grava, por isso só é oferecida nele (<see cref="SupportsGroupColor"/>).</item>
/// </list>
/// </summary>
public sealed partial class VaultManager
{
    /// <summary>Chave do CustomData do grupo com a cor ("#RRGGBB"); só o Kavra lê.</summary>
    public const string GroupColorKey = "kavra.color";

    /// <summary>Tamanho máximo de um ícone personalizado (PNG; o app reduz para 64×64 antes).</summary>
    public const int MaxCustomIconBytes = 64 * 1024;

    private static readonly byte[] PngSignature = [0x89, 0x50, 0x4E, 0x47, 0x0D, 0x0A, 0x1A, 0x0A];

    /// <summary>PNG de um ícone personalizado do banco (cópia), ou null se não existe.</summary>
    public byte[]? GetCustomIcon(Guid vaultId, string iconId)
    {
        var db = Get(vaultId).Database;
        if (!TryParseUuid(iconId, out var uuid)) return null;
        var icon = db.CustomIcons.FirstOrDefault(i => i.Uuid.Equals(uuid));
        return icon?.ImageDataPng is { } png ? (byte[])png.Clone() : null;
    }

    /// <summary>
    /// Guarda um PNG como ícone personalizado do banco e devolve o id (hex). Se já existe um igual, reaproveita.
    /// </summary>
    public string AddCustomIcon(Guid vaultId, byte[] png)
    {
        ArgumentNullException.ThrowIfNull(png);
        if (png.Length > MaxCustomIconBytes) throw new ArgumentException("A imagem do ícone é grande demais (máx. 64 KB).");
        if (png.Length < PngSignature.Length || !png.AsSpan(0, PngSignature.Length).SequenceEqual(PngSignature))
            throw new ArgumentException("O ícone precisa ser uma imagem PNG.");
        var db = Get(vaultId).Database;
        var same = db.CustomIcons.FirstOrDefault(i => i.ImageDataPng is { } d && d.AsSpan().SequenceEqual(png));
        if (same is not null) return same.Uuid.ToHexString();
        var icon = new PwCustomIcon(new PwUuid(true), (byte[])png.Clone());
        db.CustomIcons.Add(icon);
        db.Modified = true;
        return icon.Uuid.ToHexString();
    }

    /// <summary>O banco aceita cor de grupo (KDBX 4, que grava o CustomData de grupos).</summary>
    public bool SupportsGroupColor(Guid vaultId) =>
        !Get(vaultId).Database.KdfParameters.KdfUuid.Equals(new KeePassLib.Cryptography.KeyDerivation.AesKdf().Uuid);

    /// <summary>Troca o ícone (e, se pedido, a cor: "" remove) de um grupo. A raiz também pode ter ícone.</summary>
    public void SetGroupIcon(Guid vaultId, string groupId, EntryIcon icon, string? color = null)
    {
        var db = Get(vaultId).Database;
        var group = FindGroupOrThrow(db, groupId);
        ValidateIcon(db, icon);
        var parsed = color is null ? (Color?)null : ParseColor(color);
        if (color is { Length: > 0 } && !SupportsGroupColor(vaultId))
            throw new InvalidOperationException("Este banco está no formato antigo (KDBX 3.1), que não guarda cor de pasta.");

        group.IconId = (PwIcon)icon.IconId;
        group.CustomIconUuid = icon.CustomIconId is null ? PwUuid.Zero : ParseUuid(icon.CustomIconId);
        if (parsed is { } c)
        {
            if (c.IsEmpty) group.CustomData.Remove(GroupColorKey);
            else group.CustomData.Set(GroupColorKey, ColorHex(c)!);
        }
        group.Touch(true, false);
        db.Modified = true;
    }

    private static void ValidateIcon(PwDatabase db, EntryIcon icon)
    {
        if (icon.IconId < 0 || icon.IconId >= (int)PwIcon.Count)
            throw new ArgumentException("Ícone padrão inexistente.");
        if (icon.CustomIconId is { } id &&
            (!TryParseUuid(id, out var uuid) || !db.CustomIcons.Any(i => i.Uuid.Equals(uuid))))
            throw new KeyNotFoundException("Ícone personalizado não existe neste banco.");
    }

    private static void WriteIcon(PwEntry pe, EntryIcon icon)
    {
        pe.IconId = (PwIcon)icon.IconId;
        pe.CustomIconUuid = icon.CustomIconId is null ? PwUuid.Zero : ParseUuid(icon.CustomIconId);
    }

    private static string? CustomIconHex(PwUuid uuid) => uuid.Equals(PwUuid.Zero) ? null : uuid.ToHexString();

    private static string? ColorHex(Color c) => c.IsEmpty || c.A == 0 ? null : $"#{c.R:X2}{c.G:X2}{c.B:X2}";

    /// <summary>"#RRGGBB" → cor; "" → sem cor. Outro formato lança <see cref="ArgumentException"/>.</summary>
    private static Color ParseColor(string value)
    {
        if (value.Length == 0) return Color.Empty;
        if (value.Length == 7 && value[0] == '#' &&
            int.TryParse(value.AsSpan(1), NumberStyles.HexNumber, CultureInfo.InvariantCulture, out var rgb))
            return Color.FromArgb(255, (rgb >> 16) & 0xFF, (rgb >> 8) & 0xFF, rgb & 0xFF);
        throw new ArgumentException("Cor inválida (use #RRGGBB).");
    }

    private static bool TryParseUuid(string hex, out PwUuid uuid)
    {
        uuid = PwUuid.Zero;
        if (hex.Length != 32 || !hex.All(Uri.IsHexDigit)) return false;
        uuid = new PwUuid(MemUtil.HexStringToByteArray(hex));
        return true;
    }

    private static PwUuid ParseUuid(string hex) =>
        TryParseUuid(hex, out var uuid) ? uuid : throw new KeyNotFoundException("Ícone personalizado não existe neste banco.");
}
