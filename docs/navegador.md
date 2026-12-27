# Integração com o navegador (desktop)

Extensão (Chrome/Chromium/Edge/Brave/Vivaldi e Firefox) que preenche usuário, senha e código 2FA com os bancos
abertos no Kavra, e salva logins digitados no navegador. Código da extensão: `extensao-navegador/`.
Núcleo: `Vault.Core/Browser`. Interface: `MainViewModel.Browser.cs`, configuração em **Configurações › Navegador**
(desligada por padrão).

## Arquitetura
```
Extensão (MV3) ──Native Messaging (stdin/stdout)──> Kavra --native-host ──socket local──> app Kavra aberto
```
- O **app é o dono dos dados**. O host nativo é o próprio executável (`Kavra --native-host`), sem janela e sem estado
  em disco; só repassa. O manifesto do navegador aponta para um script (`native-host.sh`/`.cmd` na pasta de dados) que
  reabre o executável com o argumento (o manifesto não aceita argumentos).
- Socket: Unix domain socket (também no Windows). Linux: `$XDG_RUNTIME_DIR/Kavra/browser.sock` (pasta 0700);
  Windows: `%APPDATA%\Kavra\browser.sock`. Um segundo Kavra não rouba o socket do primeiro.
- App fechado = o host responde `app-closed` e a extensão avisa. O host reconecta e reautentica sozinho se o app reabrir.

## Segurança
- **Canal** (`SecureChannel`): ECDH P-256 efêmero + HKDF + AES-GCM, chave por direção, nonce por contador (repetição
  ou adulteração derrubam a conexão). Só primitivas do .NET, no transporte; nada mexe no KDBX.
- **Pareamento**: a extensão pede, o app mostra "Permitir esta extensão?" com um código de 6 dígitos (derivado do
  handshake) que a extensão também mostra: o usuário confere. A chave de pareamento (32 bytes) fica no cofre do sistema
  (`ISecretStore`) e no `storage.local` da extensão.
- **Autenticação**: a cada conexão a extensão prova a chave com HMAC-SHA256 sobre a transcrição do handshake
  (prova de outra conexão não vale: impede relé).
- **Senha só sai por `get-credentials`**, e só para entradas que `VaultManager.FindByUrl` associa à URL da aba
  (a extensão pega a URL de `tabs.query`, não da página). `github.com.evil.example` não pega a senha do GitHub.
- **Nada roda sozinho na página**: não há content script nem botão injetado. Ao clicar em "Preencher" no popup,
  `fill.js` é injetado só nessa aba e naquele momento. A lista de logins nunca leva a senha.
- **Salvar login** (`save-login`): só abre o formulário de nova entrada no app, preenchido (reaproveita o fluxo do
  autofill do Android); o usuário escolhe o banco e confirma. Nada é gravado sem isso. Só http(s).
- Bancos bloqueados/fechados: `locked`. O app não desbloqueia nada pelo navegador.

## Protocolo (JSON, depois do handshake)
`pair{name}`, `auth{clientId,proof}`, `status`, `get-logins{url}`, `get-credentials{id,url}`, `get-totp{id,url}`,
`save-login{url,userName,password}`. Erros: `locked`, `not-authenticated`, `denied`, `bad-request`, `not-found`,
`no-totp`, `busy`. O host acrescenta `app-closed` e o evento `pairing-code`. O `auth` da extensão leva a `key`; o host
calcula a prova (a chave passa só pelo pipe local do navegador).

## Instalar a extensão (por enquanto, sem loja)
Os instaladores já trazem a pasta `extensao-navegador` ao lado do programa; Configurações › Navegador mostra o caminho.
1. Kavra: **Configurações › Navegador › Permitir…** (cria os manifestos do host nos navegadores que existirem).
2. Chrome/Chromium: `chrome://extensions` › modo desenvolvedor › **Carregar sem compactação** › pasta
   `extensao-navegador/` (o ID fixo vem da chave em `manifest.json`: `BrowserExtensionInfo.ChromeExtensionId`).
   Firefox: `about:debugging` › Este Firefox › **Carregar extensão temporária** › `manifest.json`.
3. Reinicie o navegador (ele lê os manifestos ao iniciar), clique no ícone do Kavra › **Parear com o Kavra** e
   confirme o código no app.

O Firefox descarta a extensão temporária ao fechar: é preciso carregá-la de novo a cada abertura (até ela ser assinada pela Mozilla).

### Navegador em Flatpak (Linux)
Chrome, Chromium, Brave, Edge e Vivaldi instalados por Flatpak funcionam **sem mudar nenhuma permissão**. Eles não enxergam o Kavra, mas
enxergam a própria pasta; ao ligar a integração, o Kavra coloca em `~/.var/app/<ID>/data/Kavra/`:
- `extensao-navegador/`: cópia da extensão. É esta que se escolhe em "Carregar sem compactação" (Configurações › Navegador mostra o caminho);
- `native-host.py`: ponte que só copia bytes (`FlatpakRelay`; usa o Python do ambiente do próprio Flatpak);
- `browser.sock`: socket onde o Kavra atende só esse navegador (`BrowserListener.TryStartRelay`) e faz o papel do host nativo.

Pareamento, código de conferência e regras de URL são os mesmos. O navegador também grava nessa pasta, então o Kavra recusa pastas
que sejam links e troca os arquivos sem seguir links. Não use `--talk-name=org.freedesktop.Flatpak`: isso daria ao navegador acesso
ao sistema inteiro. Firefox em Flatpak e navegadores em Snap ainda não são cobertos.

### Firefox recente (Linux)
O perfil passou para `~/.config/mozilla`, mas os manifestos continuam sendo lidos em `~/.mozilla/native-messaging-hosts`. O Kavra cria só
essa pasta; nunca crie `~/.mozilla/firefox`, que faria o Firefox voltar ao local antigo do perfil.

## Testes
`Vault.Core.Tests/BrowserTests.cs` e `NativeHostTests.cs` (canal, pareamento, autenticação, URL, TOTP, salvar login,
socket real, reconexão); `App.UI.Tests/BrowserIntegrationTests.cs` (diálogo, lista, registro dos manifestos);
`extensao-navegador/tests` (`npm install && npm test`: preenchimento em DOM de mentira). **Em navegador real**
(2026-12-26, Linux, bancos de teste, perfis temporários): Chrome 159 em Flatpak, com pareamento, lista de contas e preenchimento; Firefox 162, com
pareamento e lista de contas. **Não testado ainda:** o Windows (registro em HKCU e `.cmd`) e o uso no dia a dia.
