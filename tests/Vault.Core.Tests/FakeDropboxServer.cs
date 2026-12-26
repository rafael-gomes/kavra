using System.Net;
using System.Text;
using System.Text.Json.Nodes;
using Vault.Storage.Dropbox;

namespace Vault.Core.Tests;

/// <summary>
/// Imitação mínima da API do Dropbox, em memória, com as regras que importam para nós:
/// rev muda a cada gravação, mode=update com strict_conflict, content_hash, 401 com token inválido.
/// </summary>
public sealed class FakeDropboxServer : HttpMessageHandler
{
    public const string RefreshToken = "refresh-falso";
    private readonly Dictionary<string, (byte[] Content, string Rev)> _files = new(StringComparer.OrdinalIgnoreCase);
    private int _revCounter;
    private int _tokenCounter;

    public string CurrentAccessToken { get; private set; } = "";
    public int TokenRequests { get; private set; }
    public List<string> ApiArgHeaders { get; } = [];

    /// <summary>Simula outro cliente gravando direto no Dropbox.</summary>
    public string Put(string path, byte[] content)
    {
        var rev = $"rev{++_revCounter:D6}";
        _files[path] = (content, rev);
        return rev;
    }

    public byte[] Get(string path) => _files[path].Content;

    public void ExpireAccessToken() => CurrentAccessToken = "expirado-" + Guid.NewGuid();

    protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage req, CancellationToken ct)
    {
        var url = req.RequestUri!.ToString();
        if (url == "https://api.dropboxapi.com/oauth2/token")
        {
            TokenRequests++;
            var form = await req.Content!.ReadAsStringAsync(ct);
            if (!form.Contains("refresh_token=" + RefreshToken) && !form.Contains("grant_type=authorization_code"))
                return Json(HttpStatusCode.BadRequest, new JsonObject { ["error"] = "invalid_grant" });
            CurrentAccessToken = $"access-{++_tokenCounter}";
            var resp = new JsonObject { ["access_token"] = CurrentAccessToken, ["expires_in"] = 14400 };
            if (form.Contains("authorization_code")) resp["refresh_token"] = RefreshToken;
            return Json(HttpStatusCode.OK, resp);
        }

        if (req.Headers.Authorization?.Parameter != CurrentAccessToken)
            return Json(HttpStatusCode.Unauthorized, new JsonObject { ["error_summary"] = "expired_access_token/" });

        string Arg()
        {
            var h = req.Headers.GetValues("Dropbox-API-Arg").Single();
            ApiArgHeaders.Add(h);
            return h;
        }

        switch (url)
        {
            case "https://content.dropboxapi.com/2/files/download":
            {
                var path = (string)JsonNode.Parse(Arg())!["path"]!;
                if (!_files.TryGetValue(path, out var f)) return NotFound();
                var r = new HttpResponseMessage(HttpStatusCode.OK) { Content = new ByteArrayContent(f.Content) };
                r.Headers.Add("Dropbox-API-Result", new JsonObject { ["rev"] = f.Rev, ["path_display"] = path }.ToJsonString());
                return r;
            }
            case "https://content.dropboxapi.com/2/files/upload":
            {
                var arg = JsonNode.Parse(Arg())!;
                var path = (string)arg["path"]!;
                var body = await req.Content!.ReadAsByteArrayAsync(ct);
                if ((string?)arg["content_hash"] != DropboxContentHash.Compute(body))
                    return Json(HttpStatusCode.BadRequest, new JsonObject { ["error_summary"] = "content_hash_mismatch" });
                var mode = arg["mode"]!;
                var exists = _files.TryGetValue(path, out var cur);
                var conflict = (string)mode[".tag"]! switch
                {
                    "add" => exists,
                    "update" => !exists || cur.Rev != (string)mode["update"]!,
                    _ => false,
                };
                if (conflict)
                    return Json(HttpStatusCode.Conflict, new JsonObject { ["error_summary"] = "path/conflict/file/.." });
                var rev = Put(path, body);
                return Json(HttpStatusCode.OK, new JsonObject { ["rev"] = rev, ["path_display"] = path });
            }
            case "https://api.dropboxapi.com/2/files/get_metadata":
            {
                var path = (string)JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!["path"]!;
                return _files.TryGetValue(path, out var f)
                    ? Json(HttpStatusCode.OK, new JsonObject { [".tag"] = "file", ["rev"] = f.Rev })
                    : NotFound();
            }
            case "https://api.dropboxapi.com/2/files/list_folder":
            {
                var folder = ((string)JsonNode.Parse(await req.Content!.ReadAsStringAsync(ct))!["path"]!).TrimEnd('/');
                var entries = new JsonArray();
                var subfolders = new SortedSet<string>(StringComparer.OrdinalIgnoreCase);
                foreach (var (p, f) in _files)
                {
                    if (!p.StartsWith(folder + "/", StringComparison.OrdinalIgnoreCase)) continue;
                    var rest = p[(folder.Length + 1)..];
                    var slash = rest.IndexOf('/');
                    if (slash >= 0) { subfolders.Add(rest[..slash]); continue; }
                    entries.Add(new JsonObject
                    {
                        [".tag"] = "file", ["name"] = rest, ["path_display"] = p, ["rev"] = f.Rev,
                        ["server_modified"] = "2026-11-11T12:00:00Z",
                    });
                }
                foreach (var sub in subfolders)
                    entries.Add(new JsonObject { [".tag"] = "folder", ["name"] = sub, ["path_display"] = $"{folder}/{sub}" });
                return Json(HttpStatusCode.OK, new JsonObject { ["entries"] = entries, ["has_more"] = false, ["cursor"] = "c" });
            }
            default:
                return new HttpResponseMessage(HttpStatusCode.NotFound);
        }
    }

    private static HttpResponseMessage NotFound() =>
        Json(HttpStatusCode.Conflict, new JsonObject { ["error_summary"] = "path/not_found/.." });

    private static HttpResponseMessage Json(HttpStatusCode code, JsonNode body) =>
        new(code) { Content = new StringContent(body.ToJsonString(), Encoding.UTF8, "application/json") };
}
