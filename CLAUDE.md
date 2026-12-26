# Kavra — guia para o Claude Code

Gerenciador de senhas pessoal compatível com **KDBX** (KeePass), em **.NET 10 + Avalonia 12**, para
**desktop (Linux/Windows)** e **Android**. Vários bancos abertos ao mesmo tempo, cada um com sua
senha/keyfile e seu provedor (arquivo local, Dropbox, seletor de arquivos do Android/Google Drive).
Decisões técnicas: `docs/decisoes.md`.

**Idioma:** tudo em português do Brasil — conversa, comentários, mensagens da interface, nomes de testes,
documentação. Identificadores de código em inglês.

## Regras que não podem ser quebradas
1. **Nunca implementar criptografia.** KDBX, cifras, Argon2 e merge vêm do `KeePassLib.Standard`.
   No Android, usar o Keystore e as APIs do sistema. Hashes para integridade/versão (SHA-256) são permitidos.
2. **Só bancos de teste** (`samples/`, ou bancos criados nos testes). Nunca abrir ou gravar um `.kdbx` real
   durante o desenvolvimento.
3. **Nada sensível em log, mensagem de erro ou commit:** senhas, keyfiles, tokens, conteúdo de entradas,
   App key do Dropbox (fica em `secrets.props`, ignorado pelo git).
4. Senha mestra nunca em disco sem o Keystore. Buffers de senha/keyfile são zerados depois do uso.
5. Gravação de banco é sempre condicional (`UploadAsync` com a versão esperada) e, se mudou, baixa → mescla
   (`PwDatabase.MergeIn(..., Synchronize)`) → tenta de novo. Ver `VaultManager.SaveAsync`.
6. Não mudar configurações do celular do usuário (serviço de autofill, tela etc.) sem pedir.

## Estrutura
```
Vault.Storage/   IStorageProvider (+ Local, Dropbox), ISecretStore (+ secret-tool/KWallet, memória)
Vault.Core/      VaultManager (N bancos abertos), VaultCredentials, KdbxSerializer, KeyFileLoader,
                 RecentVaults, Autofill/FieldClassifier (heurística usuário/senha, sem Android)
App.UI/          Avalonia: ViewModels/MainViewModel.*.cs (partials), Views/*.axaml, Services/, Styles/
App.Desktop/     entrada desktop
App.Android/     entrada Android + nativo: Keystore, SAF, biometria, autofill, retorno OAuth
tests/Vault.Core.Tests   xUnit v2 (núcleo, Dropbox com servidor falso, keyfile, classificador)
tests/App.UI.Tests       xUnit v3 + Avalonia.Headless (fluxos de tela, capturas PNG)
tools/Vault.Sandbox      cria/abre os bancos de teste em samples/
extensao-navegador/  extensão MV3 (Chrome/Firefox): background.js, popup, fill.js; testes em tests/ (npm test, jsdom)
docs/            guias e decisões (ux, dropbox, navegador, auto-type, autofill-biometria, instaladores, macos...)
```

### Peças centrais
- `VaultManager` (Vault.Core): abre/fecha bancos, `Search`, `FindByUrl` (autofill), `ReadField`, `SaveAsync`.
  Não existe "banco atual": busca e autofill consultam todos.
- `IStorageProvider`: `ProviderId` = `"local"`, `"dropbox"`, `"documento"` (SAF do Android).
  O "caminho" é: caminho local / caminho no Dropbox (`/pasta/x.kdbx`) / URI `content://`.
  `DescribePath` dá o nome legível.
- `AppServices` (App.UI): injeta VaultManager, provedores, recentes, `TimeProvider`, `IQuickUnlock`.
  Testes montam um `AppServices` com falsos; produção usa `AppServices.CreateDefault()`.
- `PlatformHooks.Current`: o que muda por plataforma (cofre de segredos, redirect do Dropbox, provedor de
  documentos, biometria). O Android preenche em `App.Android/Application.cs` antes do Avalonia iniciar.
- `MainViewModel` é dividido em partials: `.cs` (abrir banco, keyfile, recentes, copiar), `.Navigation.cs`
  (layout adaptativo, voltar, filtros, detalhe, snackbar), `.Dropbox.cs` (conexão OAuth, navegador de pastas),
  `.Editing.cs` (criar/editar/excluir entrada), `.AutofillSave.cs` ("salvar senha"), `.CreateVault.cs` (criar banco), `.Details.cs`/`.EditExtras.cs` (detalhe completo e campos avançados), `.VaultSecurity.cs` (senha mestra/keyfile/KDF), `.Groups.cs` (pastas, árvore e gerenciar grupos), `.GroupPicker.cs` (seletor de grupo com busca), `.Sync.cs` (gravar/sincronizar, offline), `.Settings.cs` (configurações), `.Security.cs` (biometria, bloqueio automático, modo "escolher conta" do autofill), `.AutoType.cs` (auto-type desktop), `.Health.cs` (saúde dos bancos e vazamentos), `.Browser.cs` (integração com o navegador: listener, pareamento, salvar login).
- No Android há **um ViewModel por processo** (`App.SharedViewModel`), compartilhado por `MainActivity`,
  `AutofillAuthActivity` e o `KavraAutofillService`.

### Layout (docs/ux.md)
- Navegação por abas (`MainViewModel.Tabs.cs`, `SelectedTab`): < 840 barra embaixo (Senhas · Códigos · Gerador · Bancos ·
  Ajustes), uma tela por vez (lista → detalhe; desbloquear, edição etc. em tela inteira, sem a barra). ≥ 840 trilho à
  esquerda (+ Saúde); aba Senhas = lista + detalhe, as outras abas centralizadas; desbloqueio e afins em diálogo.
  A aba fica sincronizada com `IsVaultsPageOpen`/`IsSettingsOpen`/`IsHealthOpen`. Na lista, "Todas | Pastas": Pastas é o
  `GroupFilter`. Visibilidade por propriedades `Show*` (`NotifyNavigation()`).
- Toque ≥ 48 dp, texto quebra (nunca corta), ícones Material Symbols em `Styles/Icons.axaml`
  (gerados dos SVGs oficiais, Apache 2.0). Cores só por tokens `Mk*` em `Styles/AppStyles.axaml`
  (claro/escuro). O tema Fluent do Avalonia **não** tem os nomes de recurso do WinUI.

## Comandos
```bash
dotnet build Kavra.Desktop.slnf            # tudo menos Android
dotnet test Kavra.Desktop.slnf             # todos os testes
KAVRA_SCREENSHOTS=/tmp/x dotnet test tests/App.UI.Tests   # + capturas PNG de cada tela
dotnet run --project App.Desktop
dotnet run --project tools/Vault.Sandbox   # (re)cria samples/*.kdbx
./tools/gerar-capturas.sh                  # imagens e GIFs do README, com bancos fictícios
./packaging/empacotar.sh [linux|windows]   # instaladores em pacotes/ (gere DEPOIS do commit)

# Android (SDK em ~/Android/Sdk ou ANDROID_HOME; JDK 21)
dotnet build App.Android/App.Android.csproj -t:Install -f net10.0-android
adb shell am start -n dev.rafael.kavra/crc64d3212be50ae3853f.MainActivity --ez allow_screenshots true   # só Debug
```
Bancos de teste: `samples/pessoal-teste.kdbx` (senha `teste-pessoal`) e `samples/compartilhado-teste.kdbx`
(senha `teste-compartilhado` + keyfile `samples/compartilhado-teste.keyx`).

## Como trabalhar aqui
- Mudança de tela: rodar os testes de UI com `KAVRA_SCREENSHOTS` e **olhar os PNGs** (inclusive celular 412×915 e tema escuro).
  Testes headless não pegam teclado virtual, áreas seguras nem comportamento do Android: para isso, testar no aparelho.
- Toda funcionalidade nova ganha teste (núcleo em `Vault.Core.Tests`, fluxo de tela em `App.UI.Tests`). Dependências externas viram
  falsos: `FakeDropboxServer`, `FakeDocumentProvider`, `FakeQuickUnlock`, `FakeUiServices`, `FakeTimeProvider`.
- Versões de pacotes só em `Directory.Packages.props`. `Xamarin.AndroidX.Autofill` 1.3.x quebra o build do Android.
- Commits em português. O que está validado em uso real fica na tabela de recursos do `README.md`.

## Armadilhas já encontradas (não repetir)
- **Testes headless:** nunca bloquear a thread do dispatcher (`.GetAwaiter().GetResult()` no construtor do
  teste trava); usar `Task.Run(...)`. `AttachDeveloperTools` só uma vez por processo.
- **Android 15+ edge-to-edge:** `adjustResize` não encolhe a janela; `MainView` reserva a altura do teclado
  via `TopLevel.InputPane`. Raiz com `TopLevel.AutoSafeAreaPadding="True"`.
- **Campos de senha/código:** `TextInputOptions.ContentType="Password"`, `IsSensitive`, sem sugestões —
  senão o teclado da Samsung aprende o que foi digitado.
- **Seleção primária (Linux):** desde o 12.2 o Avalonia copia para ela tudo o que se seleciona com o mouse, até senha revelada. `PrimarySelectionGuard`
  impede no app inteiro (instalado em `App.axaml.cs`); ao atualizar o Avalonia, conferir se a cópia continua no `OnPointerReleased`.
- **Atualizar o Avalonia:** todos os pacotes juntos, e ler nas notas da versão o que muda em área de transferência, campos de texto e teclado do Android.
- **Trocar senha/keyfile/KDF:** feito (`VaultManager.Security.cs`, `MainViewModel.VaultSecurity.cs`; docs/seguranca-do-banco.md; testado no aparelho em 2026-11-12,
  exceto gerar keyfile novo e abrir com ele; a seção só aparece com banco aberto, aviso sem banco fica para depois). Em banco remoto a troca de chave só vale depois de enviada (`OpenVault.PreviousKey` serve para mesclar o
  remoto ainda cifrado com a chave antiga); sem conexão é desfeita. `IQuickUnlock.IsStrongOnly` permite regravar a biometria no mesmo modo.
- **Keyfile online offline:** `KeyFileCache` (Vault.Core) guarda a cópia do keyfile do Dropbox/Drive no `ISecretStore` (Keystore no Android, secret-tool no Linux; nome = SHA-256 do caminho; máx. 64 KB; só com cofre persistente e a opção de cópias offline ligada). `LoadRemoteKeyFileAsync` baixa (e atualiza a cópia) ou, sem rede/sem autorização, usa a cópia. Apagada ao esquecer o recente, em "Apagar cópias offline" e ao desligar a opção. Erros de rede do Android (`WebException "Connection failure"`, exceções Java) passam por `NetworkErrors`; o Dropbox trata toda falha da chamada HTTP como `StorageUnavailableException`. Autorização perdida = `OpenVault.NeedsReconnect` (botão Reconectar), não "sem conexão".
- **Gravar bancos remotos:** use `SaveVaultAsync` (VM) / `SaveAsync` (núcleo): sem conexão, com o cache ligado, grava só na cópia
  (`SaveOutcome.SavedOffline`) e a próxima gravação com conexão mescla e envia. `OpenVault` publica `PropertyChanged` no contexto
  de sincronização capturado na abertura (as propriedades mudam em threads de fundo).
- **Aviso de progresso:** toda gravação pedida pelo usuário usa `SaveVaultWithProgressAsync(vaultId, "Salvando “X”…")`
  ou, para trabalho com várias etapas, `RunWorkingAsync` (ignora toque duplo); o aviso (`WorkingMessage`, snackbar com barra) fica até terminar.
  Gravações automáticas de fundo (sincronização periódica, "lembrar esta conta") continuam silenciosas com `SaveVaultAsync`.
- **Dependências Android:** `Xamarin.AndroidX.Autofill` 1.3.x puxa AndroidX Core 1.19 e quebra o D8 (classes duplicadas com
  `Core.Ktx`); a 1.1.0.25 funciona. Ao atualizar, conferir o build Android.
- **Lixeira:** `VaultManager.RecycleBin.cs`, `MainViewModel.RecycleBin.cs`, `RecycleBinView` (Bancos › Lixeira). A pasta de origem vai em
  `PreviousParentGroup` E em `CustomData["Kavra.PreviousParentGroup"]`: o KeePassLib só grava `PreviousParentGroup` em KDBX 4.1 e salva em 4.0 quando
  nada exige 4.1 (o campo se perdia ao reabrir). Apagar de vez/esvaziar registra `DeletedObjects` para o merge. Copiar/mover entre bancos:
  `VaultManager.Transfer.cs` (`CopyEntry`, UUID novo, sem histórico); mover grava o destino antes de mandar a original para a lixeira.
- **Raiz do banco:** nos caminhos e na árvore de grupos a raiz aparece com o nome de EXIBIÇÃO do banco (`OpenVault.DisplayName`),
  não com o nome interno do grupo raiz do KDBX.
- **Edição é tudo-ou-nada:** `CreateEntry/UpdateEntry` validam (`ValidateEdit`) ANTES de mexer na entrada; se ela
  lançar exceção, nada foi alterado. Mantenha assim ao acrescentar campos.
- **Testes com `FakeTimeProvider`:** ele não volta no tempo e `SetUtcNow` dispara TODOS os timers pendentes — pare o
  timer do TOTP (desselecione a entrada) antes de pular o relógio, senão o teste trava disparando milhões de vezes.
- **Criar arquivo:** `UploadAsync(expectedVersion: null)` = criar; só aceita arquivo inexistente ou VAZIO (o "criar
  documento" do Android já cria vazio) e nunca sobrescreve conteúdo.
- **SAF (Android):** o modo `"w"` não trunca em alguns provedores e corromperia o `.kdbx`. Gravar com
  `"wt"` e reler para conferir (`AndroidDocumentStorageProvider`). Tomar permissão persistente.
- **Instalar no Android:** `-t:Install` pode terminar com sucesso sem reinstalar nada (o APK de Debug sai sem as DLLs e fica antigo). Confira `dumpsys package dev.rafael.kavra | grep lastUpdateTime`; se não mudou: `dotnet build App.Android/App.Android.csproj -t:SignAndroidPackage -f net10.0-android -p:EmbedAssembliesIntoApk=true` e `adb install -r App.Android/bin/Debug/net10.0-android/dev.rafael.kavra-Signed.apk`.
- **Dropbox, redirect sem barra final:** `Uri.ToString()` acrescenta "/" a `db-<appkey>://oauth2redirect`, e o Dropbox exige correspondência exata
  (`invalid_redirect_uri` no site). `DropboxAuth` usa `OriginalString`; teste em `DropboxStorageProviderTests`. Corrigido em 2026-11-12.
- **Dropbox:** todo redirect precisa estar cadastrado no console (inclusive `db-<appkey>://oauth2redirect`).
  Desktop usa `http://localhost:53682/dropbox-callback`; Android usa o esquema `db-` (ou "colar código" se
  `DropboxAndroidRedirect` = false em `secrets.props`). O app no Android é congelado em segundo plano, então
  loopback não funciona lá. Cabeçalho `Dropbox-API-Arg` precisa escapar não-ASCII.
- **Keyfile por bytes:** usa `KcpKeyFile.LoadKeyFile` (privado) por reflexão em `KeyFileLoader`; o teste
  `KeyFile_por_bytes_equivale_ao_por_caminho` protege contra mudanças na biblioteca.
- **Biometria:** rosto da Samsung é Classe 2 (fraca) e não destrava chaves do Keystore presas à biometria;
  por isso há o modo padrão (chave exige aparelho desbloqueado + prompt) e o "só digital" (chave presa à
  biometria forte). Ver `AndroidQuickUnlock` e docs/autofill-biometria.md.
- **Permissões no manifesto** (`App.Android/Properties/AndroidManifest.xml`): faltar `USE_BIOMETRIC` fez o app
  fechar ao tocar em "desbloquear" (SecurityException em `CanAuthenticate`). Chamadas ao Android usadas por
  bindings/propriedades da interface devem tratar exceções Java — um erro ali derruba o app inteiro.
  Para diagnosticar crash no aparelho: `adb logcat -d -b crash`.
- **Android recria a Activity** (girar, voltar do navegador): estado mora no ViewModel único, não na View.
- Provedores falsos devem devolver **cópias** dos bytes (o app zera buffers de keyfile).
- **Ícone do site / favicon:** `Vault.Core/Icons/FaviconFetcher.cs` (HttpClient injetável, `FaviconFetcher.CreateClient()` NÃO segue redirecionamento sozinho: cada salto é conferido; resolvedor de DNS injetável) + `IcoReader` + `MainViewModel.Favicon.cs` (aviso uma vez em `UserSettings.FaviconNoticeAccepted`, botão no fim do `IconPickerView`, só com URL http/https e nunca em pasta). Envia só host(+porta), sem Referer/cookies/credenciais; página ≤ 512 KB, imagem ≤ 1 MB, 10 s, 3 redirecionamentos; recusa localhost e IP local/privado (inclusive o que o DNS resolve); SVG recusado. O Skia do Avalonia abre ICO (também só-BMP; coberto por teste), mas o PNG embutido é extraído antes. Testes: `FaviconFetcherTests` (Core) e `Baixar_icone_do_site...`/`Icone_do_site...` (UI), sem internet. Limite: conferência do DNS é anterior à conexão (sem proteção contra rebinding).
- **QR de imagem:** `QrImage` lê pelo `WriteableBitmap`; PNG de 1 bit/cinza (Gray8) não expõe BGRA, então cai no redesenho via `RenderTargetBitmap` (coberto por teste). ZXing só decodifica: continua valendo a regra de não implementar cripto.
- **Câmera (Android, `QrScanActivity`):** `Image` do Java NÃO é fechado por `Dispose()`/`using`: chame `image.Close()` (senão `maxImages already acquired` derruba o app). `SurfaceView.SetFixedSize` recria a superfície: só abrir a câmera em `SurfaceChanged` com o tamanho final, e ignorar callbacks de rodadas antigas (`_generation`), senão `unconfigured Surface`.
- **Auto-type (desktop):** parser em `Vault.Core/AutoType`, digitação por plataforma em `App.Desktop/AutoType` (portal D-Bus no Linux,
  SendInput no Windows) atrás de `IKeyInjector`; ver docs/auto-type.md. **`MessageWriter` do Tmds.DBus é ref struct: não copiar nem usar
  `using var` (a cópia perde o estado e a chamada trava sem resposta).** Digitação validada no Linux (KDE/Wayland) e no Windows.
- **Navegador:** `Vault.Core/Browser` (SecureChannel ECDH+AES-GCM, PairedClients no ISecretStore, BrowserServer, BrowserListener em socket Unix, NativeHostBridge). O host é o próprio executável com `--native-host` (`App.Desktop/NativeHostEntry.cs`): NADA além do protocolo pode ir para o stdout nesse modo. Em dev o apphost `Kavra` não acha o dotnet: teste com `dotnet Kavra.dll --native-host`. A extensão NÃO tem content script (só injeta `fill.js` ao clicar). A senha só sai para entradas que `FindByUrl` associa à URL da aba. ID da extensão Chrome é fixo pela chave pública em `manifest.json` (`BrowserExtensionInfo`); mudar a chave = mudar o ID e o manifesto do host.
- **Foco da janela x ciclo de vida:** `IActivatableLifetime.Activated` em `App.axaml.cs` só age sobre o ViewModel COMPARTILHADO (Android); no desktop ele é nulo e o código não faz nada. No desktop quem avisa é a própria `MainWindow` (`Activated`/`Deactivated` + `DispatcherTimer` de 60 s) → `OnWindowActivated` (bloqueio automático + `SyncPendingAsync`). `SyncPendingAsync` sincroniza TODOS os bancos (baixa o que outro aparelho gravou, sem reenviar se não há alteração local); o cartão do banco tem "Sincronizar agora" e "Verificado às HH:mm". Bancos "locais" em pasta do Dropbox/Drive só mudam quando o cliente de sincronização do sistema baixa o arquivo.
