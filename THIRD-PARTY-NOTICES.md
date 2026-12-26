# Avisos de componentes de terceiros

O Kavra é distribuído sob a **GPL-3.0-or-later** ([LICENSE](LICENSE)) e usa os componentes abaixo, cada um sob a sua própria
licença. As licenças foram lidas do `.nuspec` de cada pacote em 2026-11-11 (veja [docs/licenca.md](docs/licenca.md)); refaça o
levantamento ao atualizar pacotes (`dotnet list package --include-transitive`).

## Componentes que fazem parte do programa

| Componente | Versão | Licença | Para quê |
|---|---|---|---|
| [KeePassLib.Standard](https://www.nuget.org/packages/KeePassLib.Standard) (port do KeePassLib, de Dominik Reichl) | 2.57.1 | **GPL-2.0-or-later** | Formato KDBX, cifras, Argon2, merge |
| [Avalonia](https://avaloniaui.net/) (Avalonia, .Desktop, .Android, .Themes.Fluent) | 12.1.6 | MIT | Interface multiplataforma |
| [Atkinson Hyperlegible Next e Mono](https://www.brailleinstitute.org/freefont/) (Braille Institute) | — | SIL Open Font License 1.1 ([texto](App.UI/Assets/Licencas/OFL-Atkinson-Hyperlegible.txt)) | Tipografia da interface e das senhas |
| [ZXing.Net](https://github.com/micjahn/ZXing.Net) | 0.16.11 | Apache-2.0 | Leitura de QR code |
| [Simple Icons](https://simpleicons.org/) | 16.37.0 | CC0-1.0 | Logos que identificam o serviço de uma entrada |
| [SkiaSharp](https://github.com/mono/SkiaSharp), [HarfBuzzSharp](https://github.com/mono/SkiaSharp) | (via Avalonia) | MIT | Desenho e texto |
| [CommunityToolkit.Mvvm](https://github.com/CommunityToolkit/dotnet) | 8.4.2 | MIT | MVVM |
| [Tmds.DBus.Protocol](https://github.com/tmds/Tmds.DBus) | 0.94.1 | MIT | D-Bus (portais do Linux: auto-type e atalho global) |
| System.Security.Cryptography.Pkcs / .Xml | 10.0.15 | MIT | Dependências do KeePassLib (versões fixadas por segurança) |
| [ICU](https://icu.unicode.org/) (só no AppImage) | 72.1 | Unicode License | Textos e datas conforme o idioma |
| [Runtime do AppImage](https://github.com/AppImage/type2-runtime) (só no AppImage) | 20251108 | MIT | Abrir o AppImage |
| Xamarin.AndroidX.Autofill | 1.1.0.25 | MIT (binding) + Apache-2.0 (AndroidX) | Preenchimento automático no Android |
| Xamarin.AndroidX.Core.SplashScreen | 1.0.1.15 | MIT (binding) + Apache-2.0 (AndroidX) | Tela de abertura do Android |
| Dependências transitivas AndroidX e Kotlin | — | Apache-2.0 | Android |
| [Material Symbols](https://fonts.google.com/icons) (ícones) | — | Apache-2.0 | Ícones da interface (`App.UI/Styles/Icons.axaml`, gerados dos SVGs oficiais) |

O **.NET** (runtime e bibliotecas, incluídos nos pacotes autocontidos) é distribuído pela Microsoft sob a licença MIT.

## Ferramentas de compilação e empacotamento (não distribuídas dentro do programa)

[fpm](https://github.com/jordansissel/fpm) (MIT, `.deb`/`.rpm`/Arch), [appimagetool](https://github.com/AppImage/appimagetool) (MIT, AppImage), [Inno Setup](https://jrsoftware.org/isinfo.php)
(instalador do Windows), xUnit, Avalonia.Headless e Microsoft.Extensions.TimeProvider.Testing (testes).
O pacote `AvaloniaUI.DiagnosticsSupport` só é usado em **Debug** e não entra nas versões de Release.

## Fontes da documentação

O PDF de identidade de marca (`docs/identidade/`) leva embutidas as fontes **Space Grotesk** e **Inter** (SIL OFL 1.1); elas não
vêm junto do programa.

## Marcas

*KeePass*, *KeePassXC*, *Keepass2Android*, *Dropbox*, *Google Drive*, *Android*, *Linux* e *Windows* são marcas de seus respectivos
titulares, citadas apenas para indicar compatibilidade. Os logos de serviços pertencem aos seus donos e só identificam a
entrada correspondente, sem indicar parceria ou endosso. O Kavra não é afiliado nem endossado por eles.

## Código de outros projetos

O **KeePassXC** e o **Keepass2Android** foram usados só como **referência de comportamento** (`docs/decisoes.md`); nenhum código,
ícone ou marca deles foi copiado. Convenções de *formato de dados* (campos `KP2A_URL_n`, `otp`, `TimeOtp-*`, `androidapp://`)
não são código e são livres.
