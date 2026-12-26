## O que muda

<!-- Descreva a mudança e o porquê. Link para a issue: "Fecha #123". -->

## Como testei

<!-- Testes automatizados novos, e o que você experimentou à mão (computador, Android). -->

## Checklist

- [ ] `dotnet test Kavra.Desktop.slnf` passa.
- [ ] Testes novos cobrem a mudança (núcleo em `Vault.Core.Tests`, tela em `App.UI.Tests`).
- [ ] Nenhum dado sensível em código, testes, logs ou capturas (senhas, arquivos-chave, tokens, bancos reais).
- [ ] Sem criptografia própria; gravação de banco continua condicional.
- [ ] Interface: capturas em celular (412×915) e computador, claro e escuro.
- [ ] Documentação e CHANGELOG atualizados, quando couber.
- [ ] Dependências novas têm licença compatível com a GPL-3.0-or-later e estão em `THIRD-PARTY-NOTICES.md`.
