# Revisão de licenças (2026-11-11)

> Levantamento técnico, não é parecer jurídico. Refaça ao trocar ou atualizar pacotes.

## Pacotes diretos (licença lida do `.nuspec` de cada pacote)

| Pacote | Versão | Licença | Onde | Observação |
|---|---|---|---|---|
| **KeePassLib.Standard** | 2.57.1 | **GPL-2.0-or-later** | Vault.Core | Port não oficial do KeePassLib (Dominik Reichl, Werdes). É o que obriga o app a ser GPL (abaixo) |
| Avalonia, .Desktop, .Android, .Themes.Fluent | 12.1.6 | MIT | UI | |
| CommunityToolkit.Mvvm | 8.4.2 | MIT | UI | |
| ZXing.Net | 0.16.11 | Apache-2.0 | Vault.Core | Só leitura de QR code |
| Tmds.DBus.Protocol | 0.94.1 | MIT | Desktop | |
| Xamarin.AndroidX.Autofill, .Core.SplashScreen | 1.1.0.25, 1.0.1.15 | MIT (binding) + Apache-2.0 (AndroidX) | Android | Dependências transitivas AndroidX/Kotlin são Apache-2.0 |
| AvaloniaUI.DiagnosticsSupport | 2.2.3 | **não declarada no pacote** (AvaloniaUI OÜ) | UI | **Só Debug**: no `App.UI.csproj` os assets ficam `None` fora de Debug, então não entra em Release. Conferir o APK/instalador final |
| Microsoft.NET.ILLink.Tasks | 10.0.10 | MIT | build | Só ferramenta de build |

Outros materiais: ícones **Material Symbols** (Google, Apache-2.0) em `App.UI/Styles/Icons.axaml`, gerados dos SVGs oficiais.
Logos de marcas: **Simple Icons 16.37.0** (CC0 1.0; só entram ícones sem licença própria), gerados por `tools/gerar-marcas.py`
a partir de `tools/marcas.txt` para `App.UI/Styles/BrandIcons.axaml`. As marcas pertencem aos donos e não endossam o Kavra;
o logo só identifica o serviço da entrada, ao lado do nome, e não é usado como ícone do app nem em divulgação (ver o
`DISCLAIMER.md` do Simple Icons). Muitas marcas grandes (Microsoft, Amazon, LinkedIn, bancos brasileiros) foram retiradas
da coleção a pedido delas: essas entradas mostram o ícone padrão. Os 69 ícones padrão do KeePass são desenhados com
Material Symbols (Apache-2.0) em `App.UI/Styles/KeePassIcons.axaml`.
Ícones baixados de sites ("Baixar ícone do site"): o Kavra pede ao próprio site o favicon dele, só quando o usuário toca, e guarda a
imagem no banco do usuário. Esses logos podem ser marca registrada dos donos e servem só para identificar o serviço ao lado da
entrada; o Kavra não os redistribui, não os embute no app e não os usa em divulgação.
Fontes **Atkinson Hyperlegible Next** e **Atkinson Hyperlegible Mono** (Braille Institute, SIL OFL 1.1; sem nome reservado) em
`App.UI/Assets/Fonts`, arquivos sem modificação (instâncias estáticas servidas pelo Google Fonts). A licença vai junto em
`App.UI/Assets/Licencas/OFL-Atkinson-Hyperlegible.txt`: a OFL permite embutir e redistribuir com o app, desde que o aviso acompanhe.

## O que isso significa

1. **O app, como binário distribuído, precisa ser GPL.** O KeePassLib (GPL-2.0-or-later) é linkado ao mesmo programa;
   quem recebe o app tem direito ao código-fonte completo e às mesmas liberdades. Por isso o projeto
   inteiro está sob **GPL-3.0-or-later** (o "or later" do KeePassLib permite; e a GPL-3 é compatível com Apache-2.0, que
   a GPL-2 sozinha não seria).
2. MIT, Apache-2.0 e OFL são compatíveis com GPL-3: nenhum pacote da lista bloqueia a distribuição.
3. **Código derivado do KeePassXC/Keepass2Android/KeePass** não pode ser copiado para outra licença. Neste projeto o
   Keepass2Android foi só **lido como referência** (docs/decisoes.md) e tudo foi reescrito. O que é compatibilidade de
   *formato de dados* (campos `KP2A_URL_n`, `otp`, `TimeOtp-*`, `androidapp://`) não é código e é livre.
4. **Lojas:** a Google Play aceita apps GPL (precisa oferecer o código-fonte); a App Store da Apple é incompatível com a GPL.
