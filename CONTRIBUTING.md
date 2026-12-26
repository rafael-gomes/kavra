# Guia de contribuição

Obrigado por querer ajudar o Kavra! Este guia explica como propor mudanças de um jeito que facilita a revisão. Ao participar,
você concorda em seguir o [Código de Conduta](CODE_OF_CONDUCT.md).

> **Idioma:** o projeto é em **português do Brasil**: conversa nas issues e PRs, comentários, mensagens da interface, nomes de
> testes e documentação. **Identificadores de código ficam em inglês.** Issues em inglês também são aceitas.

## Antes de começar

- **Procure uma issue existente** antes de abrir outra.
- Para algo maior que uma correção pequena (recurso novo, mudança de comportamento ou de interface), **abra uma issue primeiro**
  e espere a conversa, para ninguém gastar tempo com algo que não vai entrar.
- **Vulnerabilidade de segurança?** Não abra issue pública: siga a [política de segurança](SECURITY.md).

## Regras que não podem ser quebradas

Estas regras protegem quem usa o Kavra. Um PR que as quebre não será aceito.

1. **Nunca implementar criptografia.** KDBX, cifras, Argon2 e merge vêm do `KeePassLib.Standard`; no Android, use o Keystore e as
   APIs do sistema. Hashes para integridade ou versão (SHA-256) são permitidos.
2. **Só bancos de teste** (`samples/` ou criados nos próprios testes). Nunca abra ou grave um `.kdbx` real durante o desenvolvimento.
3. **Nada sensível em log, mensagem de erro, captura de tela ou commit:** senhas, arquivos-chave, tokens, conteúdo de entradas e
   o App key do Dropbox (fica em `secrets.props`, ignorado pelo git).
4. A **senha mestra nunca vai para o disco** sem o Keystore; buffers de senha e de arquivo-chave são **zerados** depois do uso.
5. **Gravação de banco é sempre condicional** (`UploadAsync` com a versão esperada) e, se o arquivo mudou, baixa → mescla → tenta
   de novo (veja `VaultManager.SaveAsync`).
6. Não mudar configurações do aparelho do usuário (serviço de autofill, tela etc.) sem pedir.

## Preparar o ambiente

Pré-requisitos e comandos estão no [README](README.md#compilar-do-código-fonte). Resumindo:

```bash
git clone <seu fork>
cd <pasta>
dotnet build Kavra.Desktop.slnf     # tudo, menos o Android
dotnet test  Kavra.Desktop.slnf     # deve passar antes e depois da sua mudança
dotnet run --project App.Desktop
```

Para o Android é preciso o *workload* `android`, o Android SDK e o JDK 21. As armadilhas já encontradas estão em
[CLAUDE.md](CLAUDE.md).

## Como contribuir com código

1. Faça o *fork* e crie uma branch a partir da principal: `correcao/titulo-curto` ou `recurso/titulo-curto`.
2. Faça mudanças **pequenas e focadas**: um assunto por PR.
3. **Toda funcionalidade nova ganha teste:** núcleo em `tests/Vault.Core.Tests` (xUnit v2) e fluxo de tela em
   `tests/App.UI.Tests` (xUnit v3 + Avalonia.Headless). Dependências externas viram falsos (`FakeDropboxServer`,
   `FakeDocumentProvider`, `FakeQuickUnlock`, `FakeUiServices`, `FakeTimeProvider`). Correção de erro leva um teste que falhava antes.
4. Rode `dotnet test Kavra.Desktop.slnf` e confirme que tudo passa.
5. Abra o *pull request* preenchendo o modelo.

### Estilo e convenções

- C# moderno com `Nullable` ligado. Siga o estilo do arquivo que estiver editando.
- Versões de pacotes **só** em `Directory.Packages.props` (gerenciamento central de pacotes).
- Edição de entrada é **tudo-ou-nada**: valide antes de mexer; se lançar exceção, nada pode ter sido alterado.
- Provedores falsos devem devolver **cópias** dos bytes (o app zera os buffers).
- Pacotes ou código copiado de outras fontes precisam ter licença compatível com a GPL-3.0-or-later e entrar em
  [THIRD-PARTY-NOTICES.md](THIRD-PARTY-NOTICES.md). **Não copie código do KeePass, KeePassXC ou Keepass2Android**; reimplemente.

### Mudanças de interface

- Alvos de toque de **48 dp ou mais**; o texto **quebra de linha**, nunca é cortado.
- Cores **só pelos tokens** `Mk*` de `App.UI/Styles/AppStyles.axaml` (claro e escuro). Ícones Material Symbols em `Icons.axaml`.
- Largura menor que 840 px: uma tela por vez; a partir daí, trilho de abas com lista e detalhe. Veja [docs/ux.md](docs/ux.md).
- Rode os testes com capturas e **olhe as imagens**, inclusive em tamanho de celular (412×915) e no tema escuro:

  ```bash
  KAVRA_SCREENSHOTS=/tmp/capturas dotnet test tests/App.UI.Tests
  ```

  Inclua as capturas relevantes no PR. Os testes headless não pegam teclado virtual, áreas seguras nem o comportamento do
  Android: para isso, teste no aparelho.

## Mensagens de commit

Escreva em português, no imperativo ou descrevendo o que mudou, com um resumo curto na primeira linha e, se precisar, o porquê
no corpo. Exemplos: `Detalhe da entrada: cabeçalho em duas linhas (botões não cobrem o título)`,
`Núcleo: trocar senha mestra com segurança de sincronização`.

## Checklist do pull request

- [ ] `dotnet test Kavra.Desktop.slnf` passa.
- [ ] Testes novos cobrem a mudança.
- [ ] Nenhum dado sensível em código, testes, logs ou capturas.
- [ ] Interface: capturas em celular e computador, claro e escuro.
- [ ] Documentação e [CHANGELOG](CHANGELOG.md) atualizados, quando couber.
- [ ] Dependências novas: licença compatível e registrada.

## Documentação, traduções e relatos

Melhorias na documentação, correções de texto e traduções são contribuições valiosas e não precisam de código. Ao relatar um
erro, informe a versão (em *Configurações*), o sistema, como instalou e os passos para reproduzir, **sem dados reais**.
