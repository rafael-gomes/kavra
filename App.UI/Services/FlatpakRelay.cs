namespace Kavra.Services;

/// <summary>
/// Ponte que roda DENTRO do isolamento de um navegador em Flatpak: copia bytes entre o navegador (stdin/stdout) e o socket que
/// o Kavra abre na pasta desse navegador. Não interpreta nem guarda nada. Python porque já vem no ambiente
/// org.freedesktop.Platform que esses navegadores usam, e o executável do Kavra não é visível lá dentro.
/// </summary>
internal static class FlatpakRelay
{
    public const string Script = """
        #!/usr/bin/python3 -I
        # Criado pelo Kavra (Ajustes > Navegador). Ponte entre a extensao e o aplicativo; so copia bytes.
        import json, os, socket, struct, sys, threading


        def read_exact(n):
            data = b""
            while len(data) < n:
                part = os.read(0, n - len(data))
                if not part:
                    sys.exit(0)
                data += part
            return data


        def write_all(data):
            while data:
                data = data[os.write(1, data):]


        def app_closed():
            size = struct.unpack("<I", read_exact(4))[0]
            if size > 1024 * 1024:
                sys.exit(1)
            request = json.loads(read_exact(size))
            reply = json.dumps({"ok": False, "error": "app-closed", "reqId": request.get("reqId")}).encode()
            write_all(struct.pack("<I", len(reply)) + reply)


        def from_app(app):
            try:
                while data := app.recv(65536):
                    write_all(data)
            finally:
                os._exit(0)  # o Kavra fechou: a extensao abre outra ponte no proximo pedido


        app = socket.socket(socket.AF_UNIX)
        try:
            app.connect(os.path.join(os.path.dirname(os.path.abspath(__file__)), "browser.sock"))
        except OSError:
            app_closed()
            sys.exit(0)
        threading.Thread(target=from_app, args=(app,), daemon=True).start()
        while data := os.read(0, 65536):
            app.sendall(data)

        """;
}
