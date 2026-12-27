# Instaladores (desktop)

`./packaging/empacotar.sh [linux|appimage|deb|rpm|arch|windows|macos]...` (sem argumento, todos menos `macos`, que só roda em um Mac: ver docs/macos.md) gera em `pacotes/` (ignorado pelo git),
com `.sha256` ao lado de cada arquivo e um `LEIA-ME.txt` que explica qual usar. O usuário escolhe como instalar:

| Arquivo | Para quê |
|---|---|
| `Kavra-<v>-linux-x64.tar.gz` | qualquer distro: extrair e dar dois cliques em `Instalar-Kavra` (assistente gráfico, por usuário, sem root) |
| `Kavra-<v>-x86_64.AppImage` | qualquer distro, sem instalar: tornar executável e abrir |
| `kavra_<v>_amd64.deb` | Debian, Ubuntu, Mint (`sudo apt install ./arquivo.deb`) |
| `kavra-<v>-1.x86_64.rpm` | Fedora, openSUSE, RHEL (`sudo dnf install ./arquivo.rpm`) |
| `kavra-<v>-1-x86_64.pkg.tar.zst` | Arch, CachyOS, Manjaro (`sudo pacman -U ./arquivo`) |
| `Instalar-Kavra-<v>.exe` | Windows 10/11 (Inno Setup, por usuário, sem administrador) |
| `Kavra-<v>-macos-arm64.dmg` / `-x64.dmg` | macOS 13+ (arraste `Kavra.app` para Aplicativos); **nunca testado em um Mac**, ver docs/macos.md |

Um arquivo por formato, com a versão no nome (sem cópias "nome fixo": duas cópias iguais confundiam).

- Versão: `packaging/VERSAO`. Autocontido (`dotnet publish -r <rid> --self-contained`, arquivo único): não precisa do .NET.
  O .NET publica para os dois sistemas a partir do Linux; Docker só é preciso para `deb/rpm/arch` (imagem `kavra-fpm`, feita
  de `packaging/linux-pkg/Dockerfile`, usa o fpm) e `windows` (`amake/innosetup`, roda no Wine). Sem Docker esses alvos são pulados.
  No GitHub Actions o instalador do Windows é feito em uma máquina Windows, com o Inno Setup instalado (variável `KAVRA_ISCC`).
- **Pacotes de distro** (deb/rpm/arch): instalam para todos os usuários em `/opt/kavra/Kavra` + `/usr/bin/kavra` + entrada no
  menu + ícones (16 a 512 px) + `metainfo` (lojas de aplicativos). Dependências: fontconfig, libX11, libICE, libSM e **ICU** (o .NET a carrega em tempo de execução: o `ldd` não mostra, e sem ela o
  app instala mas fecha ao abrir; por isso, teste sempre **abrindo** o app em um contêiner limpo). Testados em
  contêineres (Ubuntu 22.04, Fedora, Arch): instalam, resolvem dependências e removem limpo. O campo de dependência opcional
  (libsecret) o `fpm` não grava no Arch; vale só como recomendação no `.deb` e no LEIA-ME. A licença declarada é GPL-3.0-or-later (ver docs/licenca.md).
- **AppImage:** `packaging/appimage/` (`Dockerfile` com appimagetool e runtime fixados por SHA-256; `AppRun`). Leva a ICU do Debian 12,
  usada só se o sistema não tiver nenhuma. O app roda de uma pasta temporária, então `App.UI/Services/AppImage.cs` dá o caminho do
  arquivo `.AppImage` para o host do navegador, e a extensão é copiada para `~/.config/Kavra/extensao-navegador` ao ligar a integração.
- **Instalador gráfico do tar.gz:** o próprio executável do Kavra; aberto como `Instalar-Kavra` (ou `--instalar`) mostra o
  assistente (`App.Desktop/Installer/LinuxInstallerApp.cs`): instala em `~/.local/opt/kavra`, comando `kavra`, menu, ícone, atalho
  na área de trabalho e início com a sessão (opcionais), atualiza por cima, remove versões antigas (MeuKeepass, Kofre) e tem
  "Remover". Modo texto: `Instalar-Kavra --instalar --silencioso [--atalho] [--iniciar]` e `kavra --desinstalar --silencioso`.
  Lógica em `App.UI/Services/LinuxInstaller.cs` (testada em `LinuxInstallerTests`).
- **Windows:** por usuário, em `%LOCALAPPDATA%\Programs\Kavra`; atualizar = rodar o instalador novo (AppId fixo no `.iss`).
- **Extensão de navegador** (`extensao-navegador/`, só os arquivos de execução + ícones): vai em todos os formatos, ao lado do
  programa (`/opt/kavra/extensao-navegador`, `~/.local/opt/kavra/extensao-navegador`, `{app}\extensao-navegador`). O instalador do
  tar.gz copia a pasta que vem ao lado dele; o do Windows a troca na atualização (`[InstallDelete]`). Configurações › Navegador
  mostra o caminho. Ainda não é publicada nas lojas (o ID mudaria; ver docs/navegador.md). O host nativo é o próprio executável
  (`--native-host`), então não há arquivo extra. No Windows o `Kavra.exe` (WinExe) como host por stdin/stdout ainda não foi testado.
- Bancos e configurações ficam fora das pastas do programa em todos os formatos.
- **Pacote velho:** o script apaga `build-pacotes/` e os **arquivos** antigos de cada formato (nunca pastas: já houve um bug em que
  uma pasta extraída pelo usuário em `pacotes/` abortou o script e apagou o `tar.gz`) e carimba o commit na versão
  (`1.0.0+<commit>`, `-modificado` se há alterações não commitadas), mostrada em Configurações. Gere os pacotes depois do commit.
- O App key do Dropbox (`secrets.props`) é embutido no executável de quem empacota.
- Pendências: instalador do Windows sem assinatura de código (SmartScreen avisa) e ainda não validado em máquina real; ícone do arquivo `Instalar-Kavra` no gerenciador de arquivos não é possível (ELF não carrega ícone;
  os pacotes de distro resolvem); só x86_64 (ARM64 = trocar o RID).

## APK do Android (Release assinado)

- `./packaging/apk-release.sh` gera `pacotes/Kavra-<versão>-android.apk` (+ `.sha256`) e **confere a assinatura**: se o APK não
  verificar ou não for da chave do Kavra, o script apaga o arquivo e falha. Gere depois do commit.
- **Chave própria:** `~/.config/kavra-assinatura/kavra-release.jks` (PKCS12, RSA 4096, alias `kavra`, `CN=Kavra`, validade ~100 anos)
  e `senha.txt` (a senha em **duas linhas iguais**: o `apksigner` lê a da keystore e a da chave em linhas seguidas do mesmo arquivo).
  Ficam fora do repositório. **Faça cópia dessa pasta em lugar seguro:** sem a mesma chave não dá para atualizar um app já instalado
  (só desinstalando, e os dados do app no aparelho se perdem). O `App.Android.csproj` assina o Release com ela quando existe;
  sem ela cairia na chave de depuração (o script recusa). Impressão digital SHA-256 do certificado:
  `35:6D:A2:6D:65:DE:1E:A6:6C:B8:91:1A:1B:30:3E:66:49:F4:A5:AD:09:71:7E:C7:7B:1E:6A:2E:90:7A:DC:D3`.
- **Versão:** `versionName` = `packaging/VERSAO`; `versionCode` = X*10000 + Y*100 + Z (1.0.0 = 10000), então toda versão nova é aceita
  como atualização por cima. Instalar em outro celular: copiar o APK e abrir (precisa permitir "instalar apps desconhecidos" para o
  navegador/gerenciador de arquivos; não precisa de depuração USB). Atualizar: instalar o APK novo por cima, sem desinstalar.
- **Debug x Release:** os dois têm assinaturas diferentes. Com o Release instalado, `dotnet build -t:Install` (Debug) falha com
  `INSTALL_FAILED_UPDATE_INCOMPATIBLE`; para testar uma compilação Debug no aparelho é preciso desinstalar o Release (perde os
  dados do app). Prefira instalar o APK de Release com `adb install -r pacotes/Kavra-<versão>-android.apk`.

## Publicar uma versão

1. Veja as dependências antes de fechar a versão: `dotnet list Kavra.Desktop.slnf package --outdated`. O que valer a pena entra no mesmo PR.
   Atualize `packaging/VERSAO`, a `version` de `extensao-navegador/manifest.json` e o `CHANGELOG.md`; abra um PR.
2. Depois do merge do PR na `main` (o envio direto é bloqueado): `git switch main && git pull && git tag vX.Y.Z && git push origin vX.Y.Z`. O fluxo `release.yml` testa, gera os pacotes de computador e cria a Release
   como **rascunho**.
3. No mesmo commit, rode `./packaging/apk-release.sh` e anexe ao rascunho o `Kavra-X.Y.Z-android.apk` e o `.sha256`. O APK é gerado
   localmente porque a chave de assinatura não sai do computador do mantenedor.
4. Instale ao menos um pacote de cada sistema a partir do rascunho e só então publique.
