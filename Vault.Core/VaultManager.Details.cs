using System.Globalization;
using KeePassLib;
using KeePassLib.Cryptography;
using KeePassLib.Security;
using KeePassLib.Utility;

namespace Vault.Core;

/// <summary>
/// Detalhe completo da entrada, como no KeePassXC: campos personalizados, tags, validade, TOTP, anexos,
/// histórico e grupos. Toda a criptografia (HOTP/HMAC, base32, cifragem dos campos protegidos e dos anexos)
/// vem do KeePassLib; aqui só se organiza o que ele já oferece.
/// </summary>
public sealed partial class VaultManager
{
    private const string OtpField = "otp";
    private const string TimeOtpPrefix = "TimeOtp-";

    /// <summary>Campos que a interface trata à parte (não aparecem como "personalizados").</summary>
    private static bool IsReservedField(string key) =>
        key is PwDefs.TitleField or PwDefs.UserNameField or PwDefs.PasswordField or PwDefs.UrlField or PwDefs.NotesField
            or OtpField
        || key.StartsWith(ExtraUrlPrefix, StringComparison.Ordinal)
        || key.StartsWith(TimeOtpPrefix, StringComparison.Ordinal);

    // ---- Leitura ----------------------------------------------------------------------------------

    public EntryDetails GetDetails(EntryRef entry)
    {
        var (vault, pe) = Resolve(entry);
        var custom = pe.Strings
            .Where(kv => !IsReservedField(kv.Key))
            .OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(kv => new CustomFieldInfo(kv.Key, kv.Value.IsProtected, kv.Value.IsProtected ? null : kv.Value.ReadString()))
            .ToList();
        var attachments = pe.Binaries
            .OrderBy(kv => kv.Key, StringComparer.CurrentCultureIgnoreCase)
            .Select(kv => new AttachmentInfo(kv.Key, (long)kv.Value.Length))
            .ToList();
        return new EntryDetails(
            pe.ParentGroup?.Uuid.ToHexString() ?? "", GroupPath(vault, pe.ParentGroup),
            pe.Tags.Order(StringComparer.CurrentCultureIgnoreCase).ToList(),
            pe.Expires, pe.Expires ? Utc(pe.ExpiryTime) : null,
            Utc(pe.CreationTime), Utc(pe.LastModificationTime),
            GetTotpSource(pe) is not null, custom, attachments, (int)pe.History.UCount, IsHotpSource(GetTotpSource(pe)));
    }

    private static DateTime Utc(DateTime t) => TimeUtil.ToUtc(t, false);

    /// <summary>Caminho "Banco / Grupo / Subgrupo": a raiz aparece com o nome de exibição do banco.</summary>
    private static string GroupPath(OpenVault vault, PwGroup? group)
    {
        var names = new List<string>();
        for (var g = group; g is not null; g = g.ParentGroup)
            names.Add(g.ParentGroup is null ? vault.DisplayName : g.Name);
        names.Reverse();
        return string.Join(" / ", names);
    }

    // ---- Grupos -----------------------------------------------------------------------------------

    /// <summary>Todos os grupos do banco (raiz primeiro, em ordem de árvore; irmãos por nome), sem a lixeira.</summary>
    public IReadOnlyList<GroupInfo> GetGroups(Guid vaultId)
    {
        var vault = Get(vaultId);
        var db = vault.Database;
        var bin = db.RecycleBinEnabled ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;
        var list = new List<GroupInfo>();

        void Walk(PwGroup g, string path, int depth)
        {
            list.Add(new GroupInfo(g.Uuid.ToHexString(), depth == 0 ? vault.DisplayName : g.Name, path, depth,
                (int)g.GetEntriesCount(true) - (bin is not null && bin.IsContainedIn(g) ? (int)bin.GetEntriesCount(true) : 0),
                (int)g.IconId, CustomIconHex(g.CustomIconUuid), g.CustomData.Get(GroupColorKey)));
            // Subgrupos em ordem alfabética (o KDBX guarda na ordem de criação, que não ajuda a achar a pasta).
            foreach (var child in g.Groups.Where(c => bin is null || !ReferenceEquals(c, bin))
                         .OrderBy(c => c.Name, StringComparer.CurrentCultureIgnoreCase))
                Walk(child, path + " / " + child.Name, depth + 1);
        }

        Walk(db.RootGroup, vault.DisplayName, 0);
        return list;
    }

    /// <summary>Cria um grupo (dentro de <paramref name="parentId"/>, ou na raiz) e devolve o id dele.</summary>
    public string CreateGroup(Guid vaultId, string name, string? parentId = null)
    {
        var vault = Get(vaultId);
        var db = vault.Database;
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Dê um nome ao grupo.", nameof(name));
        var parent = parentId is null ? db.RootGroup : FindGroupOrThrow(db, parentId);
        var group = new PwGroup(true, true, name, PwIcon.Folder);
        parent.AddGroup(group, true, true);
        db.Modified = true;
        return group.Uuid.ToHexString();
    }

    /// <summary>
    /// Move um grupo (com tudo dentro) para dentro de outro. Não vale: mover a raiz ou a lixeira, mover para dentro
    /// de si mesmo ou de um descendente, nem para dentro da lixeira (use <see cref="DeleteGroup"/>).
    /// </summary>
    public void MoveGroup(Guid vaultId, string groupId, string newParentId)
    {
        var db = Get(vaultId).Database;
        var group = FindGroupOrThrow(db, groupId);
        var target = FindGroupOrThrow(db, newParentId);
        var bin = db.RecycleBinEnabled ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;

        if (group.ParentGroup is null) throw new InvalidOperationException("A raiz não pode ser movida.");
        if (bin is not null && ReferenceEquals(group, bin)) throw new InvalidOperationException("A lixeira não pode ser movida.");
        if (ReferenceEquals(group, target) || target.IsContainedIn(group))
            throw new InvalidOperationException("Um grupo não pode ser movido para dentro de si mesmo.");
        if (bin is not null && (ReferenceEquals(target, bin) || target.IsContainedIn(bin)))
            throw new InvalidOperationException("Para jogar fora, use excluir.");
        if (ReferenceEquals(group.ParentGroup, target)) return; // já está lá

        group.ParentGroup.Groups.Remove(group);
        target.AddGroup(group, true, true);
        group.Touch(false);
        db.Modified = true;
    }

    /// <summary>
    /// Move entradas (todas do mesmo banco) para um grupo. Mover não gera histórico. Devolve quantas mudaram de lugar.
    /// </summary>
    public int MoveEntries(IReadOnlyList<EntryRef> entries, string groupId)
    {
        if (entries.Count == 0) return 0;
        var vaultId = entries[0].VaultId;
        if (entries.Any(e => e.VaultId != vaultId)) throw new ArgumentException("As entradas são de bancos diferentes.");
        var db = Get(vaultId).Database;
        var target = FindGroupOrThrow(db, groupId);
        var bin = db.RecycleBinEnabled ? db.RootGroup.FindGroup(db.RecycleBinUuid, true) : null;
        if (bin is not null && (ReferenceEquals(target, bin) || target.IsContainedIn(bin)))
            throw new InvalidOperationException("Para jogar fora, use excluir.");

        int moved = 0;
        foreach (var entry in entries)
        {
            var (_, pe) = Resolve(entry);
            if (ReferenceEquals(pe.ParentGroup, target)) continue;
            pe.ParentGroup?.Entries.Remove(pe);
            target.AddEntry(pe, true, true);
            moved++;
        }
        if (moved > 0) db.Modified = true;
        return moved;
    }

    /// <summary>Renomeia um grupo (a raiz não: ela leva o nome do banco).</summary>
    public void RenameGroup(Guid vaultId, string groupId, string name)
    {
        var db = Get(vaultId).Database;
        var group = FindGroupOrThrow(db, groupId);
        if (ReferenceEquals(group, db.RootGroup)) throw new InvalidOperationException("A raiz leva o nome do banco.");
        name = name.Trim();
        if (name.Length == 0) throw new ArgumentException("Dê um nome ao grupo.", nameof(name));
        if (group.Name == name) return;
        group.Name = name;
        group.Touch(true, false);
        db.Modified = true;
    }

    /// <summary>
    /// Exclui um grupo com tudo dentro: vai para a lixeira (recuperável); se já está nela ou a lixeira está
    /// desligada, apaga de vez e registra as exclusões para o merge propagar. A raiz não pode ser excluída.
    /// </summary>
    public void DeleteGroup(Guid vaultId, string groupId)
    {
        var db = Get(vaultId).Database;
        var group = FindGroupOrThrow(db, groupId);
        var parent = group.ParentGroup ?? throw new InvalidOperationException("A raiz não pode ser excluída.");
        var bin = EnsureRecycleBin(db);
        if (bin is not null && ReferenceEquals(group, bin))
            throw new InvalidOperationException("A lixeira não pode ser excluída.");

        if (bin is not null && !group.IsContainedIn(bin))
        {
            parent.Groups.Remove(group);
            RememberOrigin(group.PreviousParentGroup = parent.Uuid, group.CustomData); // "Restaurar" devolve ao lugar certo
            bin.AddGroup(group, true, true);
            group.Touch(false);
        }
        else
        {
            var now = DateTime.UtcNow;
            foreach (var pe in group.GetEntries(true)) db.DeletedObjects.Add(new PwDeletedObject(pe.Uuid, now));
            foreach (var g in group.GetGroups(true)) db.DeletedObjects.Add(new PwDeletedObject(g.Uuid, now));
            db.DeletedObjects.Add(new PwDeletedObject(group.Uuid, now));
            parent.Groups.Remove(group);
        }
        db.Modified = true;
    }

    /// <summary>Lixeira do banco (criada se ainda não existe); null se o banco não usa lixeira.</summary>
    private static PwGroup? EnsureRecycleBin(PwDatabase db)
    {
        if (!db.RecycleBinEnabled) return null;
        var bin = db.RootGroup.FindGroup(db.RecycleBinUuid, true);
        if (bin is not null) return bin;
        bin = new PwGroup(true, true, "Lixeira", PwIcon.TrashBin) { EnableAutoType = false, EnableSearching = false };
        db.RootGroup.AddGroup(bin, true);
        db.RecycleBinUuid = bin.Uuid;
        db.RecycleBinChanged = DateTime.UtcNow;
        return bin;
    }

    /// <summary>
    /// Busca restrita a um banco e, se informado, a um grupo. <paramref name="includeSubgroups"/> false = só as
    /// entradas que estão diretamente no grupo (como uma pasta).
    /// </summary>
    public IReadOnlyList<EntryRef> SearchIn(string query, Guid vaultId, string? groupId, bool includeSubgroups = true)
    {
        var q = query.Trim();
        PwGroup? group = groupId is null ? null : FindGroupOrThrow(Get(vaultId).Database, groupId);
        return AllEntries()
            .Where(x => x.Vault.Id == vaultId &&
                        (group is null || (includeSubgroups ? x.Entry.IsContainedIn(group)
                                                            : ReferenceEquals(x.Entry.ParentGroup, group))))
            .Where(x => q.Length == 0 || Matches(x.Entry, q))
            .Select(x => ToRef(x.Vault, x.Entry))
            .ToList();
    }

    private static PwGroup FindGroupOrThrow(PwDatabase db, string hexId) =>
        hexId.Length == 32 && hexId.All(Uri.IsHexDigit)
            ? db.RootGroup.FindGroup(new PwUuid(MemUtil.HexStringToByteArray(hexId)), true)
              ?? throw new KeyNotFoundException("Grupo não existe neste banco.")
            : throw new KeyNotFoundException("Grupo não existe neste banco.");

    // ---- Anexos -----------------------------------------------------------------------------------

    public IReadOnlyList<AttachmentInfo> GetAttachments(EntryRef entry) => GetDetails(entry).Attachments;

    /// <summary>Conteúdo do anexo (cópia). Quem recebe deve zerar o buffer depois de usar.</summary>
    public byte[] ReadAttachment(EntryRef entry, string name)
    {
        var (_, pe) = Resolve(entry);
        return pe.Binaries.Get(name)?.ReadData()
               ?? throw new KeyNotFoundException($"Anexo “{name}” não existe nesta entrada.");
    }

    // ---- Histórico --------------------------------------------------------------------------------

    /// <summary>Versões anteriores da entrada, da mais recente para a mais antiga.</summary>
    public IReadOnlyList<HistoryItem> GetHistory(EntryRef entry)
    {
        var (_, pe) = Resolve(entry);
        var list = new List<HistoryItem>();
        for (uint i = 0; i < pe.History.UCount; i++)
        {
            var h = pe.History.GetAt(i);
            list.Add(new HistoryItem((int)i, Utc(h.LastModificationTime), h.Strings.ReadSafe(PwDefs.TitleField),
                h.Strings.ReadSafe(PwDefs.UserNameField), h.Strings.ReadSafe(PwDefs.UrlField)));
        }
        return list.OrderByDescending(h => h.ModifiedUtc).ToList();
    }

    public string ReadHistoryField(EntryRef entry, int index, string fieldName = PwDefs.PasswordField)
    {
        var (_, pe) = Resolve(entry);
        return pe.History.GetAt((uint)index).Strings.ReadSafe(fieldName);
    }

    /// <summary>Volta a entrada para a versão do histórico (a versão atual também vai para o histórico).</summary>
    public EntryRef RestoreHistory(EntryRef entry, int index)
    {
        var (vault, pe) = Resolve(entry);
        if (index < 0 || index >= pe.History.UCount) throw new ArgumentOutOfRangeException(nameof(index));
        pe.RestoreFromBackup((uint)index, vault.Database);
        pe.Touch(true, false);
        vault.Database.Modified = true;
        return ToRef(vault, pe);
    }

    // ---- TOTP -------------------------------------------------------------------------------------

    /// <summary>Texto da configuração TOTP para o formulário (otpauth://…), ou null se não há.</summary>
    public string? GetTotpSetup(EntryRef entry) => GetTotpSource(Resolve(entry).Item2);

    /// <summary>
    /// Código TOTP (RFC 6238) no instante <paramref name="now"/>, calculado pelo HOTP do KeePassLib.
    /// Só SHA-1 (o padrão da maioria dos serviços); outros algoritmos lançam <see cref="NotSupportedException"/>.
    /// </summary>
    public TotpCode GetTotp(EntryRef entry, DateTimeOffset now)
    {
        var (_, pe) = Resolve(entry);
        var p = ReadTotp(GetTotpSource(pe)) ?? throw new InvalidOperationException("Esta entrada não tem TOTP.");
        try
        {
            if (p.Algorithm != "SHA1")
                throw new NotSupportedException($"O algoritmo {p.Algorithm} do TOTP ainda não é suportado (só SHA-1).");
            long t = now.ToUnixTimeSeconds();
            var code = HmacOtp.Generate(p.Secret, (ulong)(t / p.Period), (uint)p.Digits, false, -1);
            return new TotpCode(code, p.Period - (int)(t % p.Period), p.Period);
        }
        finally
        {
            Array.Clear(p.Secret);
        }
    }

    private static bool IsHotpSource(string? source) =>
        source is not null && source.StartsWith("otpauth://hotp", StringComparison.OrdinalIgnoreCase);

    /// <summary>
    /// Gera o próximo código HOTP (RFC 4226) da entrada e avança o contador salvo nela. A alteração fica só em
    /// memória: o chamador precisa gravar o banco, senão o mesmo código seria gerado de novo. Só SHA-1.
    /// </summary>
    /// <exception cref="InvalidOperationException">A entrada não tem HOTP.</exception>
    public HotpCode NextHotp(EntryRef entry)
    {
        var (vault, pe) = Resolve(entry);
        var source = GetTotpSource(pe);
        if (!IsHotpSource(source)) throw new InvalidOperationException("Esta entrada não tem HOTP (código por contador).");
        var p = ReadTotp(source, allowHotp: true)!;
        try
        {
            if (p.Algorithm != "SHA1")
                throw new NotSupportedException($"O algoritmo {p.Algorithm} do HOTP ainda não é suportado (só SHA-1).");
            var code = HmacOtp.Generate(p.Secret, (ulong)p.Counter, (uint)p.Digits, false, -1);
            var next = System.Text.RegularExpressions.Regex.IsMatch(source!, @"([?&])counter=\d*", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                ? System.Text.RegularExpressions.Regex.Replace(source!, @"([?&])counter=\d*", $"$1counter={p.Counter + 1}", System.Text.RegularExpressions.RegexOptions.IgnoreCase)
                : source + (source!.Contains('?') ? "&" : "?") + $"counter={p.Counter + 1}";
            pe.Strings.Set(OtpField, new ProtectedString(true, next));
            pe.Touch(true, false);
            vault.Database.Modified = true;
            return new HotpCode(code, p.Counter);
        }
        finally
        {
            Array.Clear(p.Secret);
        }
    }

    private sealed record TotpParams(byte[] Secret, int Digits, int Period, string Algorithm, bool IsHotp = false, long Counter = 0);

    private static string? GetTotpSource(PwEntry pe)
    {
        var otp = pe.Strings.ReadSafe(OtpField).Trim();
        if (otp.Length > 0) return otp;

        // Formato do KeePass (plugin TrayTOTP / KeeOtp): campos TimeOtp-*.
        var secret = pe.Strings.ReadSafe(TimeOtpPrefix + "Secret-Base32").Trim();
        if (secret.Length == 0) return null;
        var length = pe.Strings.ReadSafe(TimeOtpPrefix + "Length");
        var period = pe.Strings.ReadSafe(TimeOtpPrefix + "Period");
        var algo = pe.Strings.ReadSafe(TimeOtpPrefix + "Algorithm").Replace("HMAC-", "").Replace("-", "");
        return $"otpauth://totp/x?secret={NormalizeBase32(secret)}&digits={(length.Length > 0 ? length : "6")}"
               + $"&period={(period.Length > 0 ? period : "30")}&algorithm={(algo.Length > 0 ? algo : "SHA1")}";
    }

    private static string NormalizeBase32(string s) =>
        new(s.Where(c => c is not (' ' or '-' or '=')).Select(char.ToUpperInvariant).ToArray());

    private static TotpParams? ReadTotp(string? source, bool allowHotp = false)
    {
        if (string.IsNullOrWhiteSpace(source)) return null;
        string secretText;
        int digits = 6, period = 30;
        string algorithm = "SHA1";
        bool isHotp = false;
        long counter = 0;

        if (source.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            if (!Uri.TryCreate(source, UriKind.Absolute, out var uri))
                throw new FormatException("Configuração TOTP inválida.");
            isHotp = uri.Host.Equals("hotp", StringComparison.OrdinalIgnoreCase);
            if (!isHotp && !uri.Host.Equals("totp", StringComparison.OrdinalIgnoreCase))
                throw new FormatException("Configuração TOTP inválida.");
            if (isHotp && !allowHotp)
                throw new NotSupportedException("Esta entrada usa HOTP (por contador): use “Gerar próximo código”.");
            var q = System.Web.HttpUtility.ParseQueryString(uri.Query);
            secretText = q["secret"] ?? "";
            if (int.TryParse(q["digits"], NumberStyles.None, CultureInfo.InvariantCulture, out var d)) digits = d;
            if (int.TryParse(q["period"], NumberStyles.None, CultureInfo.InvariantCulture, out var p)) period = p;
            if (long.TryParse(q["counter"], NumberStyles.None, CultureInfo.InvariantCulture, out var c)) counter = c;
            if (!string.IsNullOrWhiteSpace(q["algorithm"])) algorithm = q["algorithm"]!.ToUpperInvariant().Replace("-", "");
        }
        else
        {
            secretText = source;
        }

        var secret = MemUtil.ParseBase32(NormalizeBase32(secretText));
        if (secret is not { Length: > 0 } || digits is < 4 or > 10 || period is < 1 or > 600)
            throw new FormatException("Chave ou parâmetros TOTP inválidos.");
        return new TotpParams(secret, digits, period, algorithm, isHotp, counter);
    }

    private static void WriteTotp(PwEntry pe, string input, string title)
    {
        foreach (var key in pe.Strings.Select(kv => kv.Key)
                     .Where(k => k == OtpField || k.StartsWith(TimeOtpPrefix, StringComparison.Ordinal)).ToList())
            pe.Strings.Remove(key);

        var t = input.Trim();
        if (t.Length == 0) return;

        string uri;
        if (t.StartsWith("otpauth://", StringComparison.OrdinalIgnoreCase))
        {
            Array.Clear(ReadTotp(t, allowHotp: true)!.Secret); // valida antes de gravar
            uri = t;
        }
        else
        {
            var secret = NormalizeBase32(t);
            Array.Clear(ReadTotp(secret)!.Secret);
            var label = Uri.EscapeDataString(title.Length > 0 ? title : "Kavra");
            uri = $"otpauth://totp/{label}?secret={secret}&period=30&digits=6&issuer={label}";
        }
        pe.Strings.Set(OtpField, new ProtectedString(true, uri));
    }

    // ---- Gravação dos campos extras (usado por CreateEntry/UpdateEntry) -------------------------------

    private static List<string> Clean(IEnumerable<string> urls) =>
        urls.Select(u => u.Trim()).Where(u => u.Length > 0).Distinct().ToList();

    private static void ApplyEdit(OpenVault vault, PwEntry pe, EntryEdit edit)
    {
        var db = vault.Database;
        pe.Strings.Set(PwDefs.TitleField, new ProtectedString(db.MemoryProtection.ProtectTitle, edit.Title));
        pe.Strings.Set(PwDefs.UserNameField, new ProtectedString(db.MemoryProtection.ProtectUserName, edit.UserName));
        pe.Strings.Set(PwDefs.UrlField, new ProtectedString(db.MemoryProtection.ProtectUrl, edit.Url));
        pe.Strings.Set(PwDefs.NotesField, new ProtectedString(db.MemoryProtection.ProtectNotes, edit.Notes));
        if (edit.Password is not null)
            pe.Strings.Set(PwDefs.PasswordField, new ProtectedString(true, edit.Password));
        if (edit.ExtraUrls is not null) WriteExtraUrls(pe, edit.ExtraUrls);
        if (edit.CustomFields is not null) WriteCustomFields(pe, edit.CustomFields);
        if (edit.Tags is not null)
        {
            pe.Tags.Clear();
            foreach (var tag in Clean(edit.Tags).Order(StringComparer.CurrentCultureIgnoreCase)) pe.AddTag(tag);
        }
        if (edit.Expires is { } expires)
        {
            pe.Expires = expires;
            if (expires && edit.ExpiryUtc is { } when) pe.ExpiryTime = Utc(when);
        }
        if (edit.Totp is not null) WriteTotp(pe, edit.Totp, edit.Title);
        if (edit.Attachments is not null) WriteAttachments(pe, edit.Attachments);
        if (edit.AutoType is not null) WriteAutoType(pe, edit.AutoType);
        if (edit.Icon is not null) WriteIcon(pe, edit.Icon);
        if (edit.Color is not null) pe.BackgroundColor = ParseColor(edit.Color);
    }

    private static HashSet<string> ValidateCustomFields(IReadOnlyList<CustomFieldEdit> fields)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var f in fields)
        {
            var name = f.Name.Trim();
            if (name.Length == 0) throw new ArgumentException("Todo campo personalizado precisa de um nome.");
            if (IsReservedField(name)) throw new ArgumentException($"“{name}” é um nome reservado.");
            if (!names.Add(name)) throw new ArgumentException($"O campo “{name}” aparece duas vezes.");
        }
        return names;
    }

    private static HashSet<string> ValidateAttachments(PwEntry? pe, IReadOnlyList<AttachmentEdit> attachments)
    {
        var names = new HashSet<string>(StringComparer.Ordinal);
        foreach (var a in attachments)
        {
            if (string.IsNullOrWhiteSpace(a.Name)) throw new ArgumentException("Todo anexo precisa de um nome.");
            if (!names.Add(a.Name)) throw new ArgumentException($"O anexo “{a.Name}” aparece duas vezes.");
            if (a.Data is null && pe?.Binaries.Get(a.Name) is null)
                throw new KeyNotFoundException($"Anexo “{a.Name}” não existe nesta entrada.");
        }
        return names;
    }

    /// <summary>Confere tudo que pode falhar ANTES de alterar a entrada (a edição é tudo-ou-nada).</summary>
    private static void ValidateEdit(PwDatabase db, PwEntry? pe, EntryEdit edit)
    {
        if (edit.CustomFields is not null) ValidateCustomFields(edit.CustomFields);
        if (edit.Attachments is not null) ValidateAttachments(pe, edit.Attachments);
        if (edit.GroupId is { } gid) FindGroupOrThrow(db, gid);
        if (edit.AutoType is not null) ValidateAutoType(edit.AutoType);
        if (edit.Icon is not null) ValidateIcon(db, edit.Icon);
        if (edit.Color is not null) ParseColor(edit.Color);
        var t = edit.Totp?.Trim();
        if (!string.IsNullOrEmpty(t)) Array.Clear(ReadTotp(t, allowHotp: true)!.Secret);
    }

    private static void WriteCustomFields(PwEntry pe, IReadOnlyList<CustomFieldEdit> fields)
    {
        var names = ValidateCustomFields(fields);
        foreach (var key in pe.Strings.Select(kv => kv.Key).Where(k => !IsReservedField(k) && !names.Contains(k)).ToList())
            pe.Strings.Remove(key);
        foreach (var f in fields)
            pe.Strings.Set(f.Name.Trim(), new ProtectedString(f.IsProtected, f.Value));
    }

    private static void WriteAttachments(PwEntry pe, IReadOnlyList<AttachmentEdit> attachments)
    {
        var names = ValidateAttachments(pe, attachments);
        foreach (var key in pe.Binaries.Select(kv => kv.Key).Where(k => !names.Contains(k)).ToList())
            pe.Binaries.Remove(key);
        foreach (var a in attachments.Where(a => a.Data is not null))
            pe.Binaries.Set(a.Name, new ProtectedBinary(true, a.Data!));
    }

    /// <summary>true se aplicar <paramref name="edit"/> mudaria alguma coisa (evita histórico à toa).</summary>
    private static bool WouldChange(PwEntry pe, EntryEdit edit)
    {
        bool Differs(string field, string value) => pe.Strings.ReadSafe(field) != value;

        if (Differs(PwDefs.TitleField, edit.Title) || Differs(PwDefs.UserNameField, edit.UserName)
            || Differs(PwDefs.UrlField, edit.Url) || Differs(PwDefs.NotesField, edit.Notes)
            || (edit.Password is not null && Differs(PwDefs.PasswordField, edit.Password)))
            return true;

        if (edit.ExtraUrls is not null && !ExtraUrlsOf(pe).SequenceEqual(Clean(edit.ExtraUrls))) return true;

        if (edit.CustomFields is not null)
        {
            var current = pe.Strings.Where(kv => !IsReservedField(kv.Key))
                .Select(kv => (kv.Key, Value: kv.Value.ReadString(), kv.Value.IsProtected))
                .OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
            var wanted = edit.CustomFields.Select(f => (Key: f.Name.Trim(), f.Value, f.IsProtected))
                .OrderBy(x => x.Key, StringComparer.Ordinal).ToList();
            if (!current.SequenceEqual(wanted)) return true;
        }

        if (edit.Tags is not null &&
            !pe.Tags.ToHashSet(StringComparer.Ordinal).SetEquals(Clean(edit.Tags))) return true;

        if (edit.Expires is { } expires)
        {
            if (expires != pe.Expires) return true;
            if (expires && edit.ExpiryUtc is { } when && Math.Abs((Utc(when) - Utc(pe.ExpiryTime)).TotalSeconds) >= 1)
                return true;
        }

        if (edit.Totp is not null && edit.Totp.Trim() != (GetTotpSource(pe) ?? "")) return true;

        if (edit.Attachments is not null)
        {
            if (edit.Attachments.Any(a => a.Data is not null)) return true;
            if (!pe.Binaries.Select(kv => kv.Key).ToHashSet(StringComparer.Ordinal)
                    .SetEquals(edit.Attachments.Select(a => a.Name))) return true;
        }

        if (edit.AutoType is not null && AutoTypeDiffers(pe, edit.AutoType)) return true;
        if (edit.Icon is not null && ((int)pe.IconId != edit.Icon.IconId || CustomIconHex(pe.CustomIconUuid) != edit.Icon.CustomIconId)) return true;
        if (edit.Color is not null && ColorHex(pe.BackgroundColor) != (edit.Color.Length == 0 ? null : edit.Color.ToUpperInvariant())) return true;

        return edit.GroupId is { } gid && pe.ParentGroup?.Uuid.ToHexString() != gid;
    }
}
