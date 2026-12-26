using System.Net;
using System.Net.Sockets;
using System.Text;
using Vault.Core.Icons;

namespace Vault.Core.Tests;

/// <summary>Busca do ícone do site, só com um handler falso (nenhum teste acessa a internet).</summary>
public sealed class FaviconFetcherTests
{
    // PNG 1×1 válido.
    private static readonly byte[] Png = Convert.FromBase64String(
        "iVBORw0KGgoAAAANSUhEUgAAAAEAAAABCAYAAAAfFcSJAAAADUlEQVR42mNk+M9QDwADhgGAWjR9awAAAABJRU5ErkJggg==");

    private static byte[] PngTagged(byte tag) { var b = (byte[])Png.Clone(); b[^1] = tag; return b; } // PNG "diferente"

    private sealed class FakeHandler(Func<HttpRequestMessage, HttpResponseMessage> respond) : HttpMessageHandler
    {
        public List<HttpRequestMessage> Requests { get; } = [];
        public List<string> Urls { get; } = [];

        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            Requests.Add(request);
            Urls.Add(request.RequestUri!.AbsoluteUri);
            await Task.Yield();
            ct.ThrowIfCancellationRequested();
            return respond(request);
        }
    }

    private static HttpResponseMessage Ok(byte[] body, string type = "application/octet-stream") =>
        new(HttpStatusCode.OK) { Content = new ByteArrayContent(body) { Headers = { ContentType = new(type) } } };

    private static HttpResponseMessage Html(string html) => Ok(Encoding.UTF8.GetBytes(html), "text/html");
    private static HttpResponseMessage NotFound() => new(HttpStatusCode.NotFound);

    private static HttpResponseMessage Redirect(string to, HttpStatusCode code = HttpStatusCode.Found)
    {
        var r = new HttpResponseMessage(code);
        r.Headers.Location = new Uri(to, UriKind.RelativeOrAbsolute);
        return r;
    }

    private static readonly IPAddress PublicIp = IPAddress.Parse("93.184.216.34");

    private static (FaviconFetcher Fetcher, FakeHandler Handler) Make(
        Func<HttpRequestMessage, HttpResponseMessage> respond, Func<string, IPAddress[]>? dns = null, TimeSpan? timeout = null)
    {
        var handler = new FakeHandler(respond);
        var fetcher = new FaviconFetcher(FaviconFetcher.CreateClient(handler),
            (host, _) => Task.FromResult(dns?.Invoke(host) ?? [PublicIp])) { Timeout = timeout ?? TimeSpan.FromSeconds(10) };
        return (fetcher, handler);
    }

    private static async Task<FaviconException> FailsAsync(FaviconFetcher f, string url)
        => await Assert.ThrowsAsync<FaviconException>(() => f.FetchAsync(url));

    [Fact]
    public async Task Link_rel_icon_com_caminho_relativo()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/" => Html("""<html><head><link rel="icon" type="image/png" href="/static/i.png"></head></html>"""),
            "/static/i.png" => Ok(Png),
            _ => NotFound(),
        });
        var img = await f.FetchAsync("https://exemplo.com/login?x=1");
        Assert.Equal("png", img.Format);
        Assert.Equal(Png, img.Data);
        Assert.Equal(["https://exemplo.com/", "https://exemplo.com/static/i.png"], h.Urls);
    }

    [Fact]
    public async Task Link_rel_com_caminho_absoluto_e_atributos_em_qualquer_ordem()
    {
        var (f, h) = Make(r => r.RequestUri!.Host switch
        {
            "exemplo.com" => Html("<LINK HREF='https://cdn.exemplo.net/a.png?v=1&amp;w=2' rel='Shortcut Icon'>"),
            "cdn.exemplo.net" => Ok(Png),
            _ => NotFound(),
        });
        await f.FetchAsync("https://exemplo.com");
        Assert.Equal("https://cdn.exemplo.net/a.png?v=1&w=2", h.Urls[1]);
    }

    [Fact]
    public async Task Sem_link_tenta_favicon_ico()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(Convert.FromHexString("000001000100")) : Html("<html></html>"));
        var img = await f.FetchAsync("https://exemplo.com/a/b");
        Assert.Equal("ico", img.Format);
        Assert.Equal(["https://exemplo.com/", "https://exemplo.com/favicon.ico"], h.Urls);
    }

    [Fact]
    public async Task Pagina_com_erro_ainda_tenta_favicon_ico()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(Png) : new HttpResponseMessage(HttpStatusCode.InternalServerError));
        Assert.Equal("png", (await f.FetchAsync("https://exemplo.com")).Format);
    }

    [Fact]
    public async Task Escolhe_o_maior_png_ate_256()
    {
        var html = """
            <link rel="icon" sizes="16x16" href="/16.png" type="image/png">
            <link rel="icon" sizes="32x32" href="/32.png" type="image/png">
            <link rel="icon" sizes="192x192" href="/192.png" type="image/png">
            <link rel="icon" sizes="512x512" href="/512.png" type="image/png">
            <link rel="apple-touch-icon" href="/apple.png">
            <link rel="mask-icon" href="/mask.svg">
            """;
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/" ? Html(html) : Ok(PngTagged((byte)r.RequestUri.AbsolutePath.Length)));
        await f.FetchAsync("https://exemplo.com");
        Assert.Equal("https://exemplo.com/192.png", h.Urls[1]); // 192 > apple (180 presumido) > 32 > 512 (grande) > 16
    }

    [Fact]
    public void Ordem_dos_candidatos()
    {
        var page = new Uri("https://x.com/");
        var links = FaviconFetcher.ParseLinks("""
            <link rel="icon" sizes="16x16" href="/16.png"><link rel="icon" href="/sem.ico">
            <link rel="icon" sizes="512x512" href="/512.png"><link rel="icon" sizes="64x64" href="/64.ico">
            <link rel="icon" sizes="64x64" href="/64.png" type="image/png">
            """, page);
        var order = FaviconFetcher.Rank(links).Select(c => c.Uri.AbsolutePath).ToArray();
        Assert.Equal(["/64.png", "/64.ico", "/sem.ico", "/512.png", "/16.png"], order);
    }

    [Fact]
    public async Task Link_dentro_de_comentario_e_ignorado()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/" ? Html("<!-- <link rel=icon href=/velho.png> -->") : NotFound());
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal(FaviconProblem.NoIcon, ex.Problem);
        Assert.DoesNotContain("https://exemplo.com/velho.png", h.Urls);
    }

    [Fact]
    public async Task Svg_e_recusado_com_mensagem_propria()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/"
            ? Html("""<link rel="icon" type="image/svg+xml" href="/i.svg">""") : NotFound());
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal(FaviconProblem.SvgOnly, ex.Problem);
        Assert.Equal("O site só oferece ícone em SVG", ex.Message);
        Assert.DoesNotContain(h.Urls, u => u.EndsWith(".svg")); // nem baixa
    }

    [Fact]
    public async Task Conteudo_svg_servido_como_ico_tambem_e_recusado()
    {
        var (f, _) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico"
            ? Ok(Encoding.UTF8.GetBytes("<?xml version=\"1.0\"?><svg xmlns=\"http://www.w3.org/2000/svg\"/>")) : NotFound());
        Assert.Equal(FaviconProblem.SvgOnly, (await FailsAsync(f, "https://exemplo.com")).Problem);
    }

    [Fact]
    public async Task Svg_na_pagina_mas_png_no_favicon_ico_serve()
    {
        var (f, _) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/" => Html("""<link rel="icon" href="/i.svg">"""),
            "/favicon.ico" => Ok(Png),
            _ => NotFound(),
        });
        Assert.Equal("png", (await f.FetchAsync("https://exemplo.com")).Format);
    }

    [Theory]
    [InlineData(new byte[] { 0xFF, 0xD8, 0xFF, 0xE0, 0, 0 }, "jpeg")]
    [InlineData(new byte[] { (byte)'G', (byte)'I', (byte)'F', (byte)'8', (byte)'9', (byte)'a' }, "gif")]
    [InlineData(new byte[] { (byte)'R', (byte)'I', (byte)'F', (byte)'F', 0, 0, 0, 0, (byte)'W', (byte)'E', (byte)'B', (byte)'P' }, "webp")]
    public async Task Aceita_jpeg_gif_e_webp(byte[] body, string format)
    {
        var (f, _) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(body) : NotFound());
        Assert.Equal(format, (await f.FetchAsync("https://exemplo.com")).Format);
    }

    [Fact]
    public async Task Lixo_que_nao_e_imagem_nao_conta()
    {
        var (f, _) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Html("<html>erro bonito</html>") : NotFound());
        Assert.Equal(FaviconProblem.NoIcon, (await FailsAsync(f, "https://exemplo.com")).Problem);
    }

    [Fact]
    public async Task Imagem_acima_de_1_MB_e_recusada_pelo_tamanho_e_pelo_fluxo()
    {
        var big = new byte[FaviconFetcher.MaxImageBytes + 1];
        Png.CopyTo(big, 0);
        // Com Content-Length.
        var (f, _) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(big) : NotFound());
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal(FaviconProblem.TooLarge, ex.Problem);
        Assert.Equal("Imagem grande demais", ex.Message);

        // Sem Content-Length (corpo em fluxo).
        var (f2, _) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new NoLengthStream(big)) } : NotFound());
        Assert.Equal(FaviconProblem.TooLarge, (await FailsAsync(f2, "https://exemplo.com")).Problem);

        // Exatamente 1 MB passa.
        var exact = new byte[FaviconFetcher.MaxImageBytes];
        Png.CopyTo(exact, 0);
        var (f3, _) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(exact) : NotFound());
        Assert.Equal("png", (await f3.FetchAsync("https://exemplo.com")).Format);
    }

    private sealed class NoLengthStream(byte[] data) : Stream
    {
        private readonly MemoryStream _inner = new(data);
        public override bool CanRead => true;
        public override bool CanSeek => false;
        public override bool CanWrite => false;
        public override long Length => throw new NotSupportedException();
        public override long Position { get => throw new NotSupportedException(); set => throw new NotSupportedException(); }
        public override void Flush() { }
        public override int Read(byte[] buffer, int offset, int count) => _inner.Read(buffer, offset, count);
        public override long Seek(long offset, SeekOrigin origin) => throw new NotSupportedException();
        public override void SetLength(long value) => throw new NotSupportedException();
        public override void Write(byte[] buffer, int offset, int count) => throw new NotSupportedException();
    }

    [Fact]
    public async Task Pagina_acima_de_512_KB_e_lida_so_ate_o_limite()
    {
        // O link está no começo; o resto é enchimento muito além de 512 KB.
        var html = """<link rel="icon" href="/i.png">""" + new string(' ', FaviconFetcher.MaxPageBytes * 3);
        var (f, _) = Make(r => r.RequestUri!.AbsolutePath == "/"
            ? new HttpResponseMessage(HttpStatusCode.OK) { Content = new StreamContent(new NoLengthStream(Encoding.UTF8.GetBytes(html))) }
            : r.RequestUri.AbsolutePath == "/i.png" ? Ok(Png) : NotFound());
        Assert.Equal("png", (await f.FetchAsync("https://exemplo.com")).Format);

        // Link depois do limite: não é visto, cai no /favicon.ico (que não existe).
        var late = new string(' ', FaviconFetcher.MaxPageBytes + 10) + """<link rel="icon" href="/tarde.png">""";
        var (f2, h2) = Make(r => r.RequestUri!.AbsolutePath == "/" ? Html(late) : NotFound());
        Assert.Equal(FaviconProblem.NoIcon, (await FailsAsync(f2, "https://exemplo.com")).Problem);
        Assert.DoesNotContain("https://exemplo.com/tarde.png", h2.Urls);
    }

    [Fact]
    public async Task Segue_ate_3_redirecionamentos_e_para_no_quarto()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/" => Redirect("/a"),
            "/a" => Redirect("/b"),
            "/b" => Redirect("https://www.exemplo.com/c"),
            "/c" => Html("""<link rel="icon" href="/i.png">"""),
            "/i.png" => Ok(Png),
            _ => NotFound(),
        });
        await f.FetchAsync("https://exemplo.com");
        Assert.Contains("https://www.exemplo.com/i.png", h.Urls); // relativo à página final

        var (f4, _) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/" => Redirect("/a"), "/a" => Redirect("/b"), "/b" => Redirect("/c"), "/c" => Redirect("/d"),
            "/d" => Html("""<link rel="icon" href="/i.png">"""), "/i.png" => Ok(Png), _ => NotFound(),
        });
        Assert.Equal(FaviconProblem.NoIcon, (await FailsAsync(f4, "https://exemplo.com")).Problem); // 4 saltos: desiste
    }

    [Fact]
    public async Task Redirecionamento_para_endereco_local_e_recusado()
    {
        var (f, h) = Make(r => r.RequestUri!.Host == "exemplo.com" ? Redirect("http://192.168.0.1/admin") : Ok(Png));
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal(FaviconProblem.PrivateAddress, ex.Problem);
        Assert.Equal(["https://exemplo.com/"], h.Urls);
    }

    [Fact]
    public async Task Redirecionamento_para_outro_esquema_e_ignorado()
    {
        var (f, h) = Make(r => Redirect("ftp://exemplo.com/x"));
        Assert.Equal(FaviconProblem.NoIcon, (await FailsAsync(f, "https://exemplo.com")).Problem);
        Assert.DoesNotContain(h.Urls, u => u.StartsWith("ftp"));
    }

    [Theory]
    [InlineData("http://localhost/x")]
    [InlineData("https://LOCALHOST:8443")]
    [InlineData("https://app.localhost")]
    [InlineData("http://127.0.0.1")]
    [InlineData("http://127.5.5.5:8080/a")]
    [InlineData("http://10.0.0.5")]
    [InlineData("http://172.16.0.1")]
    [InlineData("http://172.31.255.255")]
    [InlineData("http://192.168.1.1")]
    [InlineData("http://169.254.169.254/latest/meta-data")]
    [InlineData("http://[::1]/")]
    [InlineData("http://[fc00::1]/")]
    [InlineData("http://[fd12:3456::1]/")]
    [InlineData("http://[::ffff:192.168.1.1]/")]
    public async Task Recusa_localhost_e_enderecos_locais_sem_enviar_nada(string url)
    {
        var (f, h) = Make(_ => Ok(Png));
        var ex = await FailsAsync(f, url);
        Assert.Equal(FaviconProblem.PrivateAddress, ex.Problem);
        Assert.Equal("Endereço local não permitido", ex.Message);
        Assert.Empty(h.Requests);
    }

    [Theory]
    [InlineData("172.15.0.1")]
    [InlineData("172.32.0.1")]
    [InlineData("8.8.8.8")]
    [InlineData("2606:4700::1111")]
    public void Enderecos_publicos_passam(string ip) => Assert.False(FaviconFetcher.IsPrivate(IPAddress.Parse(ip)));

    [Fact]
    public async Task Nome_que_resolve_para_endereco_privado_e_recusado()
    {
        var (f, h) = Make(_ => Ok(Png), dns: host => host == "intranet.exemplo.com" ? [IPAddress.Parse("10.1.2.3")] : [PublicIp]);
        Assert.Equal(FaviconProblem.PrivateAddress, (await FailsAsync(f, "https://intranet.exemplo.com")).Problem);
        Assert.Empty(h.Requests);

        // Um dos endereços ser privado basta (rebinding por resposta mista).
        var (f2, h2) = Make(_ => Ok(Png), dns: _ => [PublicIp, IPAddress.Loopback]);
        Assert.Equal(FaviconProblem.PrivateAddress, (await FailsAsync(f2, "https://exemplo.com")).Problem);
        Assert.Empty(h2.Requests);
    }

    [Fact]
    public async Task Icone_em_host_local_declarado_pela_pagina_e_ignorado()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath switch
        {
            "/" => Html("""<link rel="icon" href="http://192.168.0.9/i.png"><link rel="icon" href="/ok.png" sizes="16x16">"""),
            "/ok.png" => Ok(Png),
            _ => NotFound(),
        });
        await f.FetchAsync("https://exemplo.com");
        Assert.DoesNotContain(h.Urls, u => u.Contains("192.168"));
    }

    [Theory]
    [InlineData("")]
    [InlineData("github.com")]
    [InlineData("ftp://exemplo.com")]
    [InlineData("androidapp://com.exemplo")]
    [InlineData("não é url")]
    public async Task Url_que_nao_e_http_ou_https_e_recusada(string url)
    {
        var (f, h) = Make(_ => Ok(Png));
        Assert.Equal(FaviconProblem.InvalidUrl, (await FailsAsync(f, url)).Problem);
        Assert.Empty(h.Requests);
    }

    [Fact]
    public async Task A_requisicao_nao_leva_caminho_query_credenciais_cookies_nem_referer()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(Png) : Html("<html/>"));
        await f.FetchAsync("https://rafael:senha-secreta@exemplo.com:8443/conta/privada?token=abc123#frag");

        Assert.Equal(["https://exemplo.com:8443/", "https://exemplo.com:8443/favicon.ico"], h.Urls);
        foreach (var req in h.Requests)
        {
            Assert.Equal("", req.RequestUri!.UserInfo);
            Assert.Null(req.Headers.Referrer);
            Assert.False(req.Headers.Contains("Cookie"));
            Assert.False(req.Headers.Contains("Authorization"));
            Assert.Equal("Kavra", req.Headers.UserAgent.ToString());
        }
        Assert.DoesNotContain(h.Urls, u => u.Contains("senha") || u.Contains("token") || u.Contains("conta"));
    }

    [Fact]
    public async Task Esquema_http_da_entrada_e_mantido()
    {
        var (f, h) = Make(r => r.RequestUri!.AbsolutePath == "/favicon.ico" ? Ok(Png) : NotFound());
        await f.FetchAsync("http://exemplo.com/x");
        Assert.All(h.Urls, u => Assert.StartsWith("http://exemplo.com/", u));
    }

    [Fact]
    public async Task Tempo_total_esgotado_vira_erro_de_tempo()
    {
        var handler = new HangingHandler();
        var f = new FaviconFetcher(FaviconFetcher.CreateClient(handler), (_, _) => Task.FromResult(new[] { PublicIp }))
        { Timeout = TimeSpan.FromMilliseconds(150) };
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal(FaviconProblem.Timeout, ex.Problem);
    }

    private sealed class HangingHandler : HttpMessageHandler
    {
        protected override async Task<HttpResponseMessage> SendAsync(HttpRequestMessage request, CancellationToken ct)
        {
            await Task.Delay(Timeout.Infinite, ct);
            return new HttpResponseMessage();
        }
    }

    [Fact]
    public async Task Cancelar_pelo_usuario_nao_vira_erro_de_tempo()
    {
        var f = new FaviconFetcher(FaviconFetcher.CreateClient(new HangingHandler()), (_, _) => Task.FromResult(new[] { PublicIp }));
        using var cts = new CancellationTokenSource(100);
        await Assert.ThrowsAnyAsync<OperationCanceledException>(() => f.FetchAsync("https://exemplo.com", cts.Token));
    }

    [Fact]
    public async Task Falha_de_rede_vira_sem_conexao()
    {
        var handler = new FakeHandler(_ => throw new HttpRequestException("falhou"));
        var f = new FaviconFetcher(FaviconFetcher.CreateClient(handler), (_, _) => Task.FromResult(new[] { PublicIp }));
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal(FaviconProblem.NoConnection, ex.Problem);
        Assert.Equal("Sem conexão", ex.Message);
        Assert.DoesNotContain("exemplo", ex.Message);
    }

    [Fact]
    public async Task Dns_que_falha_vira_sem_conexao()
    {
        var f = new FaviconFetcher(FaviconFetcher.CreateClient(new FakeHandler(_ => Ok(Png))),
            (_, _) => throw new SocketException((int)SocketError.HostNotFound));
        Assert.Equal(FaviconProblem.NoConnection, (await FailsAsync(f, "https://exemplo.com")).Problem);
    }

    [Fact]
    public async Task Site_sem_ico_nem_link_diz_que_nao_oferece()
    {
        var (f, _) = Make(_ => NotFound());
        var ex = await FailsAsync(f, "https://exemplo.com");
        Assert.Equal("O site não oferece ícone", ex.Message);
    }

    // ---------- ICO ----------

    private static byte[] IcoWith(params (int size, byte[] data)[] images)
    {
        using var ms = new MemoryStream();
        using var w = new BinaryWriter(ms);
        w.Write((ushort)0); w.Write((ushort)1); w.Write((ushort)images.Length);
        int offset = 6 + 16 * images.Length;
        foreach (var (size, data) in images)
        {
            w.Write((byte)(size >= 256 ? 0 : size)); w.Write((byte)(size >= 256 ? 0 : size));
            w.Write((byte)0); w.Write((byte)0); w.Write((ushort)1); w.Write((ushort)32);
            w.Write(data.Length); w.Write(offset);
            offset += data.Length;
        }
        foreach (var (_, data) in images) w.Write(data);
        return ms.ToArray();
    }

    [Fact]
    public void Ico_extrai_o_maior_png()
    {
        var small = PngTagged(1);
        var large = PngTagged(2);
        var ico = IcoWith((16, small), (48, large), (32, PngTagged(3)));
        Assert.True(IcoReader.IsIco(ico));
        Assert.Equal(large, IcoReader.ExtractBestPng(ico));
    }

    [Fact]
    public void Ico_so_com_bmp_ou_corrompido_nao_extrai()
    {
        Assert.Null(IcoReader.ExtractBestPng(IcoWith((16, [40, 0, 0, 0, 1, 2, 3, 4]))));
        var broken = IcoWith((16, PngTagged(1)));
        broken[6 + 12] = 0xFF; broken[6 + 13] = 0xFF; // offset fora do arquivo
        Assert.Null(IcoReader.ExtractBestPng(broken));
        Assert.Null(IcoReader.ExtractBestPng(Png));
        Assert.False(IcoReader.IsIco([0, 0, 1, 0, 0, 0]));
    }
}
