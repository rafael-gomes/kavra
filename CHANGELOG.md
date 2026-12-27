# Changelog

Todas as mudanças relevantes do Kavra são registradas aqui. O formato segue o
[Keep a Changelog](https://keepachangelog.com/pt-BR/1.1.0/) e o projeto adota o
[Versionamento Semântico](https://semver.org/lang/pt-BR/).

## [Não lançado]

## [1.0.2] - 2026-12-26

### Adicionado

- Linux: a extensão funciona no Chrome, Chromium, Brave, Edge e Vivaldi instalados por Flatpak, sem mudar as permissões deles.

### Corrigido

- Windows: o instalador e o programa mostram a mesma versão nas propriedades do arquivo.
- Linux: a extensão não encontrava o Kavra no Firefox recente, que guarda o perfil em `~/.config/mozilla`.

## [1.0.1] - 2026-12-26

### Alterado

- Avalonia 12.2.2.

### Segurança

- Linux: selecionar um texto com o mouse continua sem copiá-lo para a seleção primária (o Avalonia 12.2 passou a fazer isso, inclusive
  com senhas reveladas).
- Android: o campo Usuário pede ao teclado que não aprenda o que foi digitado.

## [1.0.0] - 2026-12-26

Primeira versão pública.

### Adicionado

- **Extensão de navegador (desktop):** preenche usuário, senha e código 2FA e salva logins; canal local cifrado, pareamento com
  confirmação por código, nada injetado na página sem clique. Ver `docs/navegador.md`.

- **Núcleo multi-banco:** abre vários bancos KDBX ao mesmo tempo, cada um com senha e/ou arquivo-chave; busca unificada.
- **Armazenamento:** arquivo local, Dropbox (OAuth PKCE, navegador de pastas, arquivo-chave no Dropbox) e seletor de arquivos do
  Android (inclui Google Drive).
- **Gravação segura:** escrita condicional com mesclagem (`MergeIn`) quando o arquivo mudou em outro aparelho.
- **Cache offline:** abre bancos remotos sem conexão e envia as alterações depois.
- **Entradas:** criar, editar, excluir (lixeira) e mover; campos personalizados, tags, validade, anexos, histórico e TOTP;
  gerador de senhas.
- **QR code do TOTP:** botão "Ler QR code de uma imagem" no formulário da entrada (PNG, JPEG, BMP, WebP; ZXing.Net, Apache-2.0);
  aceita `otpauth://` e o QR de migração do Google Authenticator (`otpauth-migration://`, com lista para escolher a conta).
- **Códigos de verificação:** aba própria com os códigos de todos os bancos, HOTP e importação em lote (Google Authenticator,
  `otpauth://`, e JSON sem criptografia do Aegis, andOTP e Bitwarden).
- **Saúde dos bancos:** senhas fracas, repetidas e vencidas, e verificação de vazamentos sob pedido (Have I Been Pwned).
- **Lixeira:** restaurar para a pasta de origem, apagar de vez e esvaziar. **Copiar ou mover** entradas entre bancos abertos.
- **Ícones** de entradas e pastas, com cor, imagem própria e favicon do site (só quando pedido).
- **Leitura de senhas:** fonte Atkinson Hyperlegible, números e símbolos coloridos e tela "letra por letra".
- **Pastas em escala:** navegação por pastas, seletor de pasta com busca, mover pasta e entrada.
- **Segurança do banco:** trocar senha mestra e arquivo-chave, gerar arquivo-chave, ajustar e medir o Argon2.
- **Android:** preenchimento automático consultando todos os bancos, "lembrar esta conta", "salvar senha", sugestões na faixa do
  teclado, biometria (digital e rosto) com Keystore, bloqueio de captura de tela, bloqueio automático e limpeza da área de
  transferência.
- **Desktop:** auto-type (digitar usuário e senha na janela em foco) com sequências no estilo KeePass, atalho global, portal
  `RemoteDesktop` no Linux e `SendInput` no Windows.
- **Interface:** layout adaptável (uma tela por vez no celular, lista e detalhe lado a lado no computador), tema claro, escuro ou do sistema.
- **Instalação:** instalador do Windows (Inno Setup); no Linux, AppImage, `tar.gz` com instalador gráfico por usuário e pacotes `.deb`,
  `.rpm` e Arch.
- **Identidade visual:** nome, ícone (desktop e Android adaptativo, com versão monocromática) e documento de marca.
- **Repositório:** README (pt-BR e inglês), licença, política de segurança, guia de contribuição e modelos do GitHub.

### Segurança

- Nenhuma criptografia própria; senha mestra nunca em disco sem o Keystore; buffers zerados após o uso.

[Não lançado]: ../../compare/v1.0.2...HEAD
[1.0.2]: ../../compare/v1.0.1...v1.0.2
[1.0.1]: ../../compare/v1.0.0...v1.0.1
[1.0.0]: ../../releases/tag/v1.0.0
