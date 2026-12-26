# macOS

Estado (2026-11-12): **código pronto e testado só no Linux; nunca rodou em um Mac.** O Avalonia e o `App.Desktop` já são
multiplataforma, então o app abre no macOS; o que mudou foi o que depende do sistema.

## O que já existe

| Peça | Arquivo | Estado |
|---|---|---|
| Cofre de segredos (Keychain) | `Vault.Storage/Secrets/KeychainSecretStore.cs` | Testado com um `security` falso (`KeychainSecretStoreTests`); falta testar no Mac |
| Host do navegador (manifestos em `~/Library/Application Support/<navegador>/NativeMessagingHosts`) | `App.UI/Services/NativeHostRegistration.cs` | Testado em pasta temporária; falta Chrome/Firefox reais |
| Pacote `.app` + `.dmg` (arm64 e x64) | `packaging/empacotar.sh macos`, `packaging/macos/` | Publica para `osx-arm64` no Linux; montagem/assinatura nunca rodou |
| Touch ID (`IQuickUnlock`) | `App.UI/Services/SecretStoreQuickUnlock.cs` (lógica) + `App.Desktop/MacOS/MacBiometricPrompt.cs` (LocalAuthentication) | Lógica testada com prompt falso (`SecretStoreQuickUnlockTests`); o prompt real nunca rodou |
| Auto-type | `App.Desktop/AutoType/MacAutoType.cs` (CGEvent, janela em foco, atalho global) + `App.UI/Services/AutoType/MacKeyMap.cs` (tabelas) | Tabelas testadas (`MacKeyMapTests`); a digitação, a janela e o atalho nunca rodaram em um Mac |
| Ícone `.icns` | `packaging/icone/app.icns` (gerado do SVG com `rsvg-convert` + script Python) | Não conferido no Finder |
| CI | job `macos` em `.github/workflows/release.yml` | Nunca rodou |

### Keychain
Usa `/usr/bin/security` (sem criptografia própria, regra 1). O segredo vai pelo **stdin** de `security -i` (nunca pela linha de
comando, que aparece em `ps`) e em **hexadecimal**, para não depender das regras de aspas do `security`. Serviço `Kavra`, conta
= chave (ou `hex:...` se tiver caracteres estranhos). Item não encontrado = código 44 = `null`. Dados do app ficam em
`~/Library/Application Support/Kavra` (`AppPaths`, via `SpecialFolder.ApplicationData`).
Na primeira leitura o macOS pode perguntar se o Kavra pode usar o item do Keychain: escolher "Sempre permitir".

### Touch ID
A senha mestra fica no Keychain (`KeychainSecretStore`, chave `quickunlock:<provedor>:<caminho>`) e só é lida depois de o
`LAContext` aprovar. O índice (quais bancos, em qual modo) fica em `~/Library/Application Support/Kavra/quickunlock.json`, sem senhas.
Dois modos, como no Android: padrão = **Touch ID ou a senha do usuário do Mac** (política `deviceOwnerAuthentication`);
"só biometria" = **apenas Touch ID** (`deviceOwnerAuthenticationWithBiometrics`, sem botão de senha). O estado vem de
`canEvaluatePolicy` na política de biometria: Mac sem Touch ID (ou sem digital cadastrada) fica `Unsupported`/`NotEnrolled`.
Um prompt só libera vários bancos. Se o item sumir do Keychain, o banco vem como "invalidado" (cadastro refeito).

**Limite de segurança, mais fraco que o Android:** no macOS a biometria é uma *porta do app*; a chave não fica presa a ela. O item
do Keychain foi criado pela ferramenta `security`, então outro processo do mesmo usuário que rode `security find-generic-password`
consegue ler a senha sem Touch ID. Prender o item à biometria de verdade (`SecAccessControl`) exige o keychain de proteção de
dados, que pede assinatura com Developer ID e perfil de provisionamento. Fica como melhoria depois da assinatura.

O prompt é feito pelo runtime do Objective-C (P/Invoke em `objc_msgSend`), sem código nativo próprio. O `reply:` do
`evaluatePolicy` pede um *bloco*; ele é montado à mão (struct no layout da libclosure, `_NSConcreteStackBlock`, função
`UnmanagedCallersOnly`). Se ao testar no Mac o app fechar ao pedir o Touch ID, comece por esse trecho.

### Auto-type
Igual ao Linux/Windows por fora (botão **Digitar** e atalho global; ver docs/auto-type.md); por dentro, `MacKeyInjector`:
- **Texto** vai como Unicode (`CGEventKeyboardSetUnicodeString`), então qualquer layout de teclado funciona.
- **Ctrl/Alt** (`^`, `%`) usam a tecla pela posição **ANSI (EUA)**, porque atalho não aceita Unicode; em layouts diferentes
  (AZERTY, ABNT2...) a tecla pode não ser a esperada, e caractere fora do ANSI (ex.: `ç`) com Ctrl/Alt dá erro claro.
  Ctrl = Control, Alt = Option; **Command não existe** nas sequências.
- Os flags de modificador são sempre definidos (inclusive 0), senão o evento herdaria o Ctrl+Opção que o usuário ainda
  segura do atalho global e a senha sairia como atalho.
- **Permissão:** precisa de Acessibilidade (Ajustes do Sistema > Privacidade e Segurança). `EnsureReadyAsync` usa
  `CGPreflightPostEventAccess`/`CGRequestPostEventAccess`; sem a permissão mostra o aviso do sistema e uma mensagem
  explicando (depois de permitir pode ser preciso reabrir o Kavra). Como a assinatura ad-hoc muda a cada build, a permissão
  pode precisar ser refeita a cada versão nova (com Developer ID ela persiste).
- **Janela em foco** (`MacActiveWindow`): título da janela focada pela API de Acessibilidade; sem título, o nome do aplicativo
  em primeiro plano (`NSWorkspace`). Com isso o atalho global digita direto quando só uma entrada combina, como no Windows.
- **Atalho global** (`MacHotkey`): **⌃⌥A** pelo Carbon (`RegisterEventHotKey`), que não pede permissão. Falha se outro app
  já usa a combinação (o app segue sem atalho).
- Não funciona em campos de senha com "entrada segura" de alguns apps, e a digitação é por evento: apps de terminal remoto/VM
  podem ignorar eventos sintéticos.

### Navegador
O socket Unix cai em `~/Library/Application Support/Kavra/browser.sock` (no macOS não existe `XDG_RUNTIME_DIR`; o caminho tem
~70 caracteres, abaixo do limite de 104 do `sockaddr_un`). O script `native-host.sh` reabre o executável de dentro do `.app` com
`--native-host`. Extensão ainda fora do pacote de loja, como nos outros sistemas.

## Como gerar o pacote (precisa de um Mac)

O .NET não assina o executável ao publicar de outro sistema e o Apple Silicon **mata** binário sem assinatura; além disso
`codesign`, `hdiutil` e `notarytool` só existem no macOS. Por isso `empacotar.sh macos` recusa rodar fora de um Mac.

```bash
# no Mac, com o .NET 10 SDK e as Ferramentas de Linha de Comando do Xcode
./packaging/empacotar.sh macos
# -> pacotes/Kavra-<versão>-macos-arm64.dmg e Kavra-<versão>-macos-x64.dmg (+ .sha256)
```

Sem certificado a assinatura é **ad-hoc**: roda no seu Mac; nos outros o Gatekeeper reclama (clique direito → Abrir).

### Assinar e notarizar (conta Apple Developer, US$ 99/ano)
1. No portal da Apple, criar o certificado **Developer ID Application** e instalá-lo no Keychain do Mac.
2. Guardar as credenciais da notarização uma vez: `xcrun notarytool store-credentials kavra --apple-id ... --team-id ... --password <senha de app>`.
3. `KAVRA_MAC_IDENTITY="Developer ID Application: Nome (TIME)" KAVRA_MAC_NOTARY_PROFILE=kavra ./packaging/empacotar.sh macos`.
   O script assina o `.app` com runtime reforçado e `packaging/macos/Kavra.entitlements` (o .NET precisa de JIT), assina o `.dmg`,
   notariza (`--wait`) e grampeia o ticket (`stapler`).
No GitHub Actions é preciso importar o certificado (`.p12` em segredo) para um keychain temporário antes do passo de empacotar;
o job atual só faz a versão ad-hoc.

## O que falta
- **Validar tudo em um Mac real**: siga o roteiro passo a passo em [macos-teste.md](macos-teste.md) (resumo: abrir o `.app`, criar/abrir banco, Keychain, Touch ID (cadastrar, desbloquear, cancelar, modo só biometria), auto-type (permissão, texto, Tab/Enter, atalho ⌃⌥A, janela em foco), Dropbox com redirect `http://localhost`).)
- Menu do app (Cmd+Q, Cmd+,) e atalhos com Cmd no lugar de Ctrl: não revisados.
- Windows ainda não tem cofre de segredos persistente (cai em memória); é um problema à parte.
- iOS: ver a especificação (seção 8); exige o workload `ios`, projeto `App.iOS` e uma extensão de autofill em Swift.
