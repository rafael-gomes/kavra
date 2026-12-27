<div align="center">

<img src="docs/imagens/logo.png" alt="Logotipo do Kavra: porta de cofre em âmbar sobre fundo índigo" width="112" height="112">

# Kavra

**O cofre de senhas que abre bancos KeePass.**

Gerenciador de senhas de código aberto para **Linux, Windows e Android**, compatível com o formato **KDBX**.<br>
Vários bancos abertos ao mesmo tempo, cada um com a sua senha, o seu arquivo-chave e o seu lugar de guardar.

[![Versão](https://img.shields.io/badge/vers%C3%A3o-1.0.2-34308A.svg)](../../releases/latest)
[![Licença: GPL v3 ou posterior](https://img.shields.io/badge/licen%C3%A7a-GPL--3.0--or--later-blue.svg)](LICENSE)
[![Plataformas: Linux | Windows | Android](https://img.shields.io/badge/plataformas-Linux%20%7C%20Windows%20%7C%20Android-lightgrey.svg)](#instalação)
[![.NET 10](https://img.shields.io/badge/.NET-10-512BD4.svg?logo=dotnet&logoColor=white)](https://dotnet.microsoft.com/)
[![Avalonia 12](https://img.shields.io/badge/UI-Avalonia%2012-8B44AC.svg)](https://avaloniaui.net/)

[**Baixar**](../../releases/latest) ·
[Instalação](#instalação) ·
[Primeiros passos](#primeiros-passos) ·
[Recursos](#recursos) ·
[Segurança](#segurança) ·
[Contribuir](#contribuir) ·
[English](README.en.md)

<img src="docs/imagens/demo-desktop.gif" alt="Demonstração no computador: abrir um banco, buscar uma entrada, revelar e copiar a senha, ver os códigos de verificação, gerar uma senha e listar os bancos" width="860">

</div>

## O que é o Kavra

O Kavra lê e grava bancos no formato aberto **KDBX**, o mesmo do KeePass, KeePassXC e Keepass2Android. Quem já tem um `.kdbx`
abre no Kavra e continua podendo abri-lo nos outros programas: o arquivo é seu e não fica preso a nenhum serviço.

- **Vários bancos ao mesmo tempo.** A busca e o preenchimento automático consultam todos de uma vez; não existe "banco atual".
- **O mesmo aplicativo no computador e no celular**, com a interface adaptada a cada tela.
- **Você escolhe onde o banco mora:** arquivo local, Dropbox ou o seletor de arquivos do Android (que inclui o Google Drive).
- **Sincroniza sem sobrescrever:** se o arquivo mudou em outro aparelho, o Kavra baixa, **mescla** e tenta de novo.
- **Funciona sem internet:** bancos remotos têm uma cópia local, e o que você altera offline é enviado depois.
- **Sem conta, sem servidor e sem telemetria.** E sem criptografia própria: KDBX, cifras e Argon2 vêm do KeePassLib.

## Capturas de tela

<table>
  <tr>
    <td align="center" width="25%"><img src="docs/imagens/demo-celular.gif" alt="Demonstração no celular" width="210"><br><sub>Demonstração</sub></td>
    <td align="center" width="25%"><img src="docs/imagens/celular-lista.png" alt="Lista de senhas de todos os bancos no celular" width="210"><br><sub>Todos os bancos juntos</sub></td>
    <td align="center" width="25%"><img src="docs/imagens/celular-detalhe.png" alt="Detalhe de uma entrada, com a senha revelada e colorida e o código TOTP" width="210"><br><sub>Senha legível e código 2FA</sub></td>
    <td align="center" width="25%"><img src="docs/imagens/celular-codigos-escuro.png" alt="Códigos de verificação no tema escuro" width="210"><br><sub>Códigos, tema escuro</sub></td>
  </tr>
</table>

<p align="center">
  <img src="docs/imagens/desktop-detalhe-escuro.png" alt="Kavra no computador, no tema escuro: lista de entradas e detalhe" width="860">
</p>

<p align="center">
  <img src="docs/imagens/desktop-saude.png" alt="Saúde dos bancos: senhas repetidas e fracas" width="425">
  <img src="docs/imagens/desktop-gerador.png" alt="Gerador de senhas" width="425">
</p>

<sub>Imagens geradas a partir da interface do aplicativo com dados fictícios (`tools/gerar-capturas.sh`).</sub>

## Recursos

A coluna **Estado** diz o que já foi validado em uso real. "Implementado" significa que existe e tem testes
automatizados, mas ainda não passou por validação manual.

| Área | Recurso | Estado |
|---|---|---|
| **Bancos** | Abrir vários bancos KDBX ao mesmo tempo, com senha e/ou arquivo-chave | Validado |
| | Criar banco novo (local ou no Dropbox) | Validado (local); implementado (Dropbox) |
| | Trocar senha mestra, arquivo-chave e parâmetros do Argon2 (com medição de tempo) | Validado |
| | Mesclar e sincronizar sem sobrescrever (escrita condicional + merge) | Validado |
| | Cache offline e envio posterior das alterações | Implementado |
| | **Buscar o que outro aparelho gravou** num banco já aberto (ao voltar o foco, a cada 60 s no desktop; também para arquivo local numa pasta do Dropbox/Drive; arquivo ainda incompleto é ignorado sem sobrescrever) | Validado no desktop |
| | Botão **"Sincronizar agora"** e hora da última verificação em cada banco (aba Bancos) | Validado no desktop |
| **Armazenamento** | Arquivo local, Dropbox (OAuth PKCE), seletor de arquivos do Android / Google Drive | Validado |
| **Entradas** | Criar, editar, excluir (com lixeira) e mover entre pastas | Validado |
| | **Tela da lixeira** (Bancos › Lixeira): restaurar para a pasta de origem, apagar de vez, esvaziar por banco | Validado no aparelho |
| | **Copiar ou mover para outro banco aberto** (primeiro o banco de destino, depois a pasta; sem o histórico; ao mover, a original vai para a lixeira do banco de origem) | Validado no aparelho |
| | Campos personalizados (inclusive protegidos), tags e histórico de alterações | Validado |
| | Validade da entrada e anexos | Implementado |
| | Código **TOTP** (verificação em duas etapas) com contagem regressiva | Validado |
| | **Código por contador (HOTP)**: importado e gerado pelo botão “Gerar próximo código” (grava o contador no banco) | Implementado |
| | **Ler QR code do TOTP** de uma imagem ou da área de transferência (`otpauth://` e migração do Google Authenticator) | Validado no aparelho (imagem e câmera) e no desktop (área de transferência) |
| | **Importar contas de verificação em lote** (QR de migração do Google Authenticator, `otpauth://`, QR da área de transferência, JSON sem criptografia do Aegis, andOTP e Bitwarden; orientação para Authy) | Implementado |
| | Gerador de senhas configurável | Validado |
| | Senhas em fonte legível (Atkinson Hyperlegible: não confunde I/l/1 nem O/0), números e símbolos coloridos e tela "letra por letra" | Validado |
| | **Ícones de entradas e pastas**: os 69 ícones do KeePass (compatíveis com KeePass/KeePassXC/KeePassium), cor, imagem própria guardada no banco e logos de 129 serviços embutidos (sem baixar nada) | Validado |
| | **Baixar o ícone do site (favicon)** no seletor de ícones: só por toque, com aviso de privacidade na primeira vez; envia só o host, recusa endereços locais e privados, vira ícone personalizado do banco | Validado |
| **Organização** | Navegação por pastas pensada para centenas de entradas, criar pasta, mover entre pastas | Validado |
| | Busca unificada em todos os bancos (título, usuário, site, notas e tags) | Validado |
| **Segurança** | Desbloqueio por biometria (digital ou rosto), com chave no Keystore do Android | Validado |
| | Bloqueio automático por inatividade (app em segundo plano) e limpeza da área de transferência | Validado no Android |
| | Bloqueio automático também no desktop (janela sem foco além do tempo das Configurações) | Validado no desktop |
| | Bloqueio de captura de tela (`FLAG_SECURE`) no Android | Validado |
| **Android** | **Preenchimento automático** consultando todos os bancos (Chrome e apps) | Validado |
| | "Lembrar esta conta" para um app ou site (depois a sugestão aparece direta) | Validado |
| | "Salvar senha" ao criar uma conta | Validado |
| | Sugestões na faixa do teclado (Android 11+) | Implementado |
| **Desktop** | **Auto-type**: digita usuário e senha na janela em foco (atalho global) | Validado no Linux e no Windows |
| **Desktop** | **Extensão de navegador** (Chrome/Chromium e Firefox): preenche login e código 2FA, salva login; pareamento com código ([docs/navegador.md](docs/navegador.md)) | Implementado |
| **Saúde** | Relatório de senhas vazias, fracas, repetidas e vencidas; verificação de vazamentos sob pedido (Have I Been Pwned, k-anonimato: só 5 caracteres do hash saem do aparelho) | Validado |
| **Aparência** | Tema claro, escuro ou do sistema; layout adaptável de celular a tela larga | Validado |

O que ainda **não** existe está em [Estado do projeto](#estado-do-projeto).

## Instalação

Baixe o arquivo do seu sistema na página de **[Releases](../../releases/latest)**:

| Sistema | Arquivo |
|---|---|
| Windows 10 ou 11 | `Instalar-Kavra-1.0.2.exe` |
| Android 8 ou mais novo | `Kavra-1.0.2-android.apk` |
| Debian, Ubuntu, Linux Mint | `kavra_1.0.2_amd64.deb` |
| Fedora, openSUSE, RHEL | `kavra-1.0.2-1.x86_64.rpm` |
| Arch, CachyOS, Manjaro | `kavra-1.0.2-1-x86_64.pkg.tar.zst` |
| Qualquer Linux, sem instalar nada | `Kavra-1.0.2-x86_64.AppImage` |
| Qualquer Linux, instalado só para o seu usuário | `Kavra-1.0.2-linux-x64.tar.gz` |

Cada arquivo tem um `.sha256` ao lado, para conferir se o download chegou inteiro:

```bash
sha256sum -c kavra_1.0.2_amd64.deb.sha256                                 # Linux
```
```powershell
(Get-FileHash .\Instalar-Kavra-1.0.2.exe -Algorithm SHA256).Hash          # Windows: compare com o .sha256
```

### Requisitos

| Sistema | Requisito |
|---|---|
| **Windows** | Windows 10 ou 11, 64 bits |
| **Linux** | x86_64 com glibc 2.31 ou mais nova (Ubuntu 20.04+, Debian 11+, Fedora, Arch e derivadas), `fontconfig` e ICU (`libicu`; o AppImage leva a sua) |
| **Android** | Android 8.0 (API 26) ou mais novo |

Não é preciso instalar o .NET: o programa já leva tudo o que precisa.

### Windows

1. Baixe `Instalar-Kavra-1.0.2.exe`.
2. Dê dois cliques e siga o assistente. A instalação é **só para o seu usuário**, sem pedir administrador.
3. Na primeira vez o Windows pode mostrar *"O Windows protegeu o computador"*, porque o instalador ainda não é assinado
   digitalmente. Clique em **Mais informações → Executar assim mesmo**.

Para **atualizar**, rode o instalador de uma versão mais nova. Para **remover**: *Configurações → Aplicativos*.

### Linux

Você escolhe como instalar.

#### Opção A: extrair e clicar (qualquer distribuição, sem senha de administrador)

```bash
tar xzf Kavra-1.0.2-linux-x64.tar.gz
cd Kavra-1.0.2-linux-x64
./Instalar-Kavra            # ou dois cliques no gerenciador de arquivos
```

Abre um assistente gráfico: marque, se quiser, o atalho na área de trabalho e o início junto com a sessão, e clique em
**Instalar**. O Kavra fica no seu usuário (`~/.local/opt/kavra`), com a entrada no menu de aplicativos e o comando `kavra`.
Para atualizar, rode o `Instalar-Kavra` de uma versão mais nova; para remover, abra-o e clique em **Remover**.

Sem interface gráfica: `./Instalar-Kavra --instalar --silencioso` (e `kavra --desinstalar --silencioso` para remover).

#### Opção B: pacote da distribuição (para todos os usuários do computador)

| Distribuição | Arquivo | Comando |
|---|---|---|
| Debian, Ubuntu, Linux Mint | `kavra_1.0.2_amd64.deb` | `sudo apt install ./kavra_1.0.2_amd64.deb` |
| Fedora, openSUSE, RHEL | `kavra-1.0.2-1.x86_64.rpm` | `sudo dnf install ./kavra-1.0.2-1.x86_64.rpm` |
| Arch, CachyOS, Manjaro | `kavra-1.0.2-1-x86_64.pkg.tar.zst` | `sudo pacman -U ./kavra-1.0.2-1-x86_64.pkg.tar.zst` |

Remover: `sudo apt remove kavra`, `sudo dnf remove kavra` ou `sudo pacman -R kavra`.

#### Opção C: AppImage (um arquivo só, sem instalar)

```bash
chmod +x Kavra-1.0.2-x86_64.AppImage
./Kavra-1.0.2-x86_64.AppImage
```

Guarde o arquivo em um lugar fixo (por exemplo, `~/Aplicativos`): a integração com o navegador aponta para ele. Se mudar de lugar,
abra o Kavra uma vez no lugar novo. Se o sistema reclamar de FUSE, instale o `fuse3` ou acrescente
`--appimage-extract-and-run` ao comando. Para atualizar, troque o arquivo; para remover, apague-o.

> **Dica (todas as opções):** instale o `libsecret` (comando `secret-tool`) para o Kavra guardar o acesso ao Dropbox no
> cofre do sistema (KWallet, GNOME Keyring). Sem ele tudo funciona, mas o login do Dropbox é pedido de novo a cada abertura.

### Android

1. No celular, baixe `Kavra-1.0.2-android.apk` da página de [Releases](../../releases/latest).
2. Abra o arquivo. Na primeira vez, o Android pede para permitir **instalar apps desconhecidos** para o navegador ou gerenciador
   de arquivos que você usou: permita, volte e toque em **Instalar**. Depois você pode retirar essa permissão.
3. Se o Play Protect avisar que não conhece o desenvolvedor, é porque o app não está na Play Store.
4. Abra o Kavra e abra ou crie um banco.
5. **Preenchimento automático** (opcional): nas configurações do Android, procure por *Serviço de preenchimento automático* (o
   caminho muda conforme o fabricante) e escolha **Kavra**. No Chrome, confira também *Configurações → Serviços de preenchimento
   automático → Preencher usando outro serviço*. O Kavra nunca muda isso por conta própria.

Para **atualizar**, instale o APK novo por cima; os dados do app são mantidos. **Não desinstale antes**: isso apaga as
configurações e as alterações feitas offline que ainda não foram enviadas.

<details>
<summary>Instalar pelo computador (adb) e conferir a assinatura</summary>

```bash
adb install -r Kavra-1.0.2-android.apk
apksigner verify --print-certs Kavra-1.0.2-android.apk
```

O certificado oficial tem a impressão SHA-256
`35:6D:A2:6D:65:DE:1E:A6:6C:B8:91:1A:1B:30:3E:66:49:F4:A5:AD:09:71:7E:C7:7B:1E:6A:2E:90:7A:DC:D3`.
</details>

### Extensão de navegador (opcional, no computador)

A extensão vem junto com o programa e ainda não está nas lojas. No Kavra, ligue *Configurações → Navegador* (a tela mostra a
pasta da extensão) e carregue essa pasta no navegador. Passo a passo em [docs/navegador.md](docs/navegador.md).

### Onde ficam os seus dados

| | Linux | Windows | Android |
|---|---|---|---|
| Bancos (`.kdbx`) | onde você os guardou | onde você os guardou | onde você os guardou |
| Configurações, recentes e cache offline | `~/.config/Kavra` | `%APPDATA%\Kavra` | área privada do app |

Atualizar ou remover o programa **nunca apaga** os seus bancos. As configurações também ficam, menos no Android, onde desinstalar
apaga a área privada do app.

## Primeiros passos

1. **Abrir um banco:** *Abrir banco* → escolha o arquivo `.kdbx` (do computador, do Dropbox ou do seletor do Android) →
   digite a senha mestra (e escolha o arquivo-chave, se o banco usar um). Repita para abrir outros bancos ao mesmo tempo.
2. **Criar um banco:** *Criar banco novo* → escolha onde salvar → defina a senha mestra.
3. **Buscar e copiar:** a busca no topo procura em todos os bancos abertos. Toque no ícone de chave para copiar a senha; ela é
   apagada da área de transferência depois de 20 segundos (ajustável em *Configurações*).
4. **Dropbox:** *Abrir banco → Dropbox → Conectar*, autorize no navegador e navegue até o arquivo. O banco passa a aparecer em
   *Recentes*. (Em compilações próprias é preciso embutir o seu *App key* do Dropbox; veja [docs/dropbox.md](docs/dropbox.md).)
5. **Biometria (Android):** ao desbloquear, marque *Lembrar com biometria* para abrir o banco com a digital ou o rosto.
6. **Auto-type (computador):** selecione a entrada e clique em **Digitar**, ou use o atalho global (Ctrl+Alt+A no Windows;
   no Linux o sistema define a tecla). Veja [docs/auto-type.md](docs/auto-type.md).

## Segurança

O Kavra existe para guardar segredos, então estas são as regras de projeto (e o que você pode esperar):

- **Sem criptografia própria.** Cifras, derivação de chave (Argon2) e merge vêm do KeePassLib; no Android a biometria usa o
  Keystore do sistema.
- A **senha mestra nunca vai para o disco** sem a proteção do Keystore, e os buffers de senha e de arquivo-chave são zerados
  depois do uso.
- **Nada sensível em log, mensagem de erro ou commit**: senhas, arquivos-chave, tokens e conteúdo de entradas.
- **Escrita segura:** gravar é sempre condicional à versão esperada; se o arquivo mudou, baixa → mescla → tenta de novo.
- **Limpeza e bloqueio:** a área de transferência é limpa depois de um tempo, e os bancos bloqueiam sozinhos após 5 minutos
  (padrão) com o app em segundo plano. No Android, a captura de tela é bloqueada.
- O Kavra é um **software novo e sem auditoria independente**. Mantenha **backups** dos seus bancos.

Encontrou uma vulnerabilidade? **Não abra uma issue pública.** Leia a [política de segurança](SECURITY.md).

## Compatibilidade com o KeePass

O Kavra lê e grava **KDBX 3 e 4** pela biblioteca KeePassLib, e conversa com as convenções usadas por outros programas:

- campos `otp` e `TimeOtp-*` para o TOTP;
- campos `KP2A_URL_n` e endereços `androidapp://` para associar apps e sites a uma entrada (convenção do Keepass2Android);
- tags, anexos, campos personalizados, histórico e lixeira.

Bancos criados no Kavra abrem no KeePass, no KeePassXC e no Keepass2Android, e vice-versa.

## Compilar do código-fonte

### Pré-requisitos

- [.NET SDK 10](https://dotnet.microsoft.com/download)
- Para o Android: o *workload* `android` (`dotnet workload install android`), o Android SDK e o JDK 21
- Para gerar os instaladores: Docker (AppImage, pacotes `.deb`, `.rpm`, Arch e Windows) e `librsvg` (`rsvg-convert`)

### Computador (Linux e Windows)

```bash
git clone https://github.com/rafael-gomes/kavra.git
cd kavra
dotnet build Kavra.Desktop.slnf               # tudo, menos o Android
dotnet test  Kavra.Desktop.slnf               # testes automatizados
dotnet run --project App.Desktop              # abre o aplicativo
```

### Android

```bash
dotnet build App.Android/App.Android.csproj -t:Install -f net10.0-android   # compila e instala via adb
```

### App key do Dropbox

O acesso ao Dropbox exige um app registrado por quem compila (o *App key* não é segredo, mas fica fora do repositório):

```bash
cp secrets.props.example secrets.props    # arquivo ignorado pelo git
# edite e cole o seu App key; passo a passo em docs/dropbox.md
```

### Gerar os instaladores

```bash
./packaging/empacotar.sh                  # todos: tar.gz, AppImage, .deb, .rpm, Arch e Windows (em pacotes/)
./packaging/empacotar.sh linux deb        # só alguns
```

Os pacotes levam o carimbo do commit (visível em *Configurações*). Detalhes em [docs/instaladores.md](docs/instaladores.md).

### Testes

- `tests/Vault.Core.Tests`: núcleo (KDBX, merge, Dropbox com servidor falso, TOTP, auto-type, classificador de campos).
- `tests/App.UI.Tests`: fluxos de tela com Avalonia headless. Com `KAVRA_SCREENSHOTS=/pasta` eles também salvam capturas PNG de
  cada tela, claro e escuro, em tamanho de celular e de computador.
- Os testes só usam bancos criados por eles mesmos ou os de `samples/` (senhas de mentira). **Nunca use um banco real.**

## Estrutura do repositório

```
Vault.Storage/    provedores de armazenamento (arquivo local, Dropbox) e cofre de segredos (secret-tool, memória)
Vault.Core/       núcleo: VaultManager (N bancos abertos), merge, TOTP, auto-type (sequências), cache offline
App.UI/           interface Avalonia compartilhada: ViewModels, Views, estilos e serviços
App.Desktop/      ponto de entrada do computador: auto-type (portal D-Bus / SendInput), instalador gráfico do Linux
App.Android/      ponto de entrada do Android: Keystore, biometria, autofill, seletor de arquivos, retorno OAuth
tests/            testes do núcleo (xUnit v2) e da interface (xUnit v3 + Avalonia.Headless)
extensao-navegador/  extensão para Chrome/Chromium e Firefox
tools/            gerar-capturas.sh (imagens deste README), Vault.Sandbox (cria os bancos de teste em samples/) e Vault.Compare (compara dois bancos, só leitura)
packaging/        scripts e arquivos dos instaladores (Linux, Windows) e do ícone
docs/             decisões, guias (Dropbox, navegador, auto-type, biometria, instaladores) e a identidade visual
```

Arquitetura em uma frase: `VaultManager` abre e fecha bancos e responde a buscas, e `IStorageProvider` abstrai onde o arquivo
está; a interface (`MainViewModel`, dividido em vários arquivos) só conversa com eles, e cada plataforma injeta o que muda
(`PlatformHooks`).

## Estado do projeto

A versão **1.0.0** é a primeira publicada. O uso diário no Linux e no Android foi validado em aparelhos reais; o que ainda só tem
testes automatizados aparece como "Implementado" na [tabela de recursos](#recursos). Em particular:

- no **Windows**, o auto-type foi validado, mas o restante teve menos uso real do que no Linux e no Android;
- a **extensão de navegador** funciona nos testes, mas precisa de mais uso real;
- o suporte a **macOS** está escrito, mas nunca rodou em um Mac, por isso não há pacote ([docs/macos.md](docs/macos.md)).

Relatos sobre esses pontos ajudam muito.

**Ideias para as próximas versões:** TOTP com SHA-256/512, anexos grandes, arrastar e soltar, teclado próprio no Android,
YubiKey, passkeys e KeeShare. O histórico de mudanças está no [CHANGELOG](CHANGELOG.md).

## Contribuir

Contribuições são bem-vindas: relatos de erro, ideias, documentação, traduções e código. Leia o
[guia de contribuição](CONTRIBUTING.md) e o [código de conduta](CODE_OF_CONDUCT.md). Em resumo:

1. abra uma *issue* descrevendo o problema ou a proposta;
2. faça o *fork*, crie uma branch e inclua **testes** para o que mudar;
3. rode `dotnet test Kavra.Desktop.slnf` e abra o *pull request*.

## Licença

O Kavra é software livre, distribuído sob a **GNU General Public License v3.0 ou posterior** ([LICENSE](LICENSE)).
A licença é exigida pela biblioteca KeePassLib (GPL-2.0-or-later), que faz parte do programa. Os componentes de terceiros e
suas licenças estão em [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md).

## Agradecimentos e avisos

- **KeePass**, de Dominik Reichl, criou o formato KDBX e a biblioteca KeePassLib; o port
  [KeePassLib.Standard](https://www.nuget.org/packages/KeePassLib.Standard) é o que o Kavra usa.
- **KeePassXC** e **Keepass2Android** inspiraram a organização da interface e as convenções de dados. Nenhum código, ícone ou
  marca deles foi copiado.
- [Avalonia](https://avaloniaui.net/) (interface), [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet),
  [Material Symbols](https://fonts.google.com/icons) (ícones) e [Atkinson Hyperlegible](https://www.brailleinstitute.org/freefont/) (fontes).
- *KeePass* é nome e marca de seus respectivos titulares. O Kavra é um projeto independente: **não é afiliado nem endossado**
  por eles. A compatibilidade com o formato KDBX é citada como fato, nunca como origem.

---

<div align="center">

Criado por **Rafael Gomes de Oliveira** · [Identidade de marca (PDF)](docs/identidade/kavra-identidade-de-marca.pdf)

</div>
