namespace Vault.Core;

/// <summary>Campo personalizado para exibir. <see cref="Value"/> é null quando protegido (lido só sob demanda).</summary>
public sealed record CustomFieldInfo(string Name, bool IsProtected, string? Value);

/// <summary>Campo personalizado para gravar.</summary>
public sealed record CustomFieldEdit(string Name, string Value, bool IsProtected);

public sealed record AttachmentInfo(string Name, long Size);

/// <summary>Anexo ao editar: <see cref="Data"/> null mantém o conteúdo atual do anexo de mesmo nome.</summary>
public sealed record AttachmentEdit(string Name, byte[]? Data);

/// <summary>Versão anterior da entrada (histórico). <see cref="Index"/> é a posição no histórico do KeePassLib.</summary>
public sealed record HistoryItem(int Index, DateTime ModifiedUtc, string Title, string UserName, string Url);

/// <summary>
/// Grupo do banco. <see cref="Path"/> = "Raiz / Redes / Trabalho"; <see cref="Depth"/> para indentar;
/// <see cref="EntryCount"/> = entradas no grupo e nos subgrupos (sem a lixeira).
/// </summary>
public sealed record GroupInfo(string Id, string Name, string Path, int Depth, int EntryCount = 0,
    int IconId = (int)KeePassLib.PwIcon.Folder, string? CustomIconId = null, string? Color = null);

/// <summary>Ícone de uma entrada ou grupo: um dos 69 padrão do KeePass (<c>PwIcon</c>) ou um personalizado do banco (hex).</summary>
public sealed record EntryIcon(int IconId, string? CustomIconId = null);

/// <summary>Entrada com código de verificação, para a aba "Códigos".</summary>
public sealed record OtpEntry(EntryRef Entry, bool IsHotp);

public sealed record TotpCode(string Code, int SecondsRemaining, int Period);

/// <summary>Código HOTP (por contador) gerado e o contador usado; o contador da entrada já foi avançado.</summary>
public sealed record HotpCode(string Code, long Counter);

/// <summary>Tudo da entrada além dos quatro campos básicos. Sem segredos (protegidos só sob demanda).</summary>
public sealed record EntryDetails(
    string GroupId, string GroupPath, IReadOnlyList<string> Tags, bool Expires, DateTime? ExpiryUtc,
    DateTime CreatedUtc, DateTime ModifiedUtc, bool HasTotp, IReadOnlyList<CustomFieldInfo> CustomFields,
    IReadOnlyList<AttachmentInfo> Attachments, int HistoryCount, bool IsHotp = false);
