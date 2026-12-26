# Auto-type (desktop)

Digita usuário/senha na janela que estiver em foco. Só desktop (Linux, Windows e macOS); no Android quem faz isso é o autofill.

## Como usar
- Botão **Digitar** no detalhe da entrada: depois da contagem (Configurações → "Auto-type", 1–10 s, padrão 3) digita a
  sequência na janela em foco. Clique no campo de destino durante a contagem.
- **Atalho global** (Windows: Ctrl+Alt+A; macOS: ⌃⌥A, lê a janela em foco como o Windows; Linux: pedido ao portal, o KDE/GNOME deixa trocar a tecla):
  - Windows: lê o título da janela em foco; uma só entrada combina → digita direto; senão abre o app para escolher
    (mesmo modo "escolher conta" do autofill), minimiza e digita.
  - Linux/Wayland: não existe como ler a janela em foco, então sempre abre para escolher.

## Sequência (padrão `{USERNAME}{TAB}{PASSWORD}{ENTER}`)
`{USERNAME} {PASSWORD} {TITLE} {URL} {NOTES} {TOTP} {S:Campo}`; teclas `{TAB} {ENTER} {BACKSPACE} {DELETE} {INSERT}
{ESC} {UP} {DOWN} {LEFT} {RIGHT} {HOME} {END} {PGUP} {PGDN} {F1}..{F12} {SPACE}` com repetição (`{TAB 2}`);
`{DELAY 500}` (pausa), `{DELAY=50}` (pausa entre teclas), `{CLEARFIELD}`; `^` Ctrl, `%` Alt, `+` Shift (valem para a próxima
tecla; grupos com parênteses não são suportados); literais `{{} {}} {+} {^} {%} {~} {(} {)}`; `~` = Enter.
Valores dos campos são digitados literalmente (uma senha com `{x}` não vira comando). Sequência inválida é recusada ao
salvar a entrada e, se chegar a digitar, **antes** de enviar qualquer tecla.

Por entrada (formulário, KDBX padrão): ligar/desligar, sequência própria e associações `título da janela | sequência`
(`*` curinga ou `//regex`). Sem associação, a entrada combina se o título dela ou o host da URL aparece no título da janela.

## Como digita
- **Windows**: `SendInput` (Unicode; Ctrl/Alt usam a tecla do layout atual). Não digita em janelas de administrador.
- **Linux**: portal `org.freedesktop.portal.RemoteDesktop` (D-Bus, `Tmds.DBus.Protocol`), keysyms X11 pelo
  `NotifyKeyboardKeysym`. Na primeira vez o sistema pede permissão; o token de restauração fica em
  `~/.config/Kavra/remote-desktop-token` (modo 600). Atalho global: `org.freedesktop.portal.GlobalShortcuts`.
- **macOS**: `CGEventPost` (Unicode; Ctrl/Alt pela tecla ANSI), atalho pelo Carbon, janela pela Acessibilidade; precisa da permissão de Acessibilidade. Detalhes em docs/macos.md.
- Nada de criptografia aqui; nenhum segredo vai a log (`TypeText.ToString()` só mostra o tamanho).

## Limites conhecidos
- macOS: código escrito, ainda não testado (só as tabelas de teclas têm teste). Windows e Linux (KDE/Wayland): testados em uso real.
- Ofuscação de digitação do KeePass (`TCATO`), `{VKEY}`, grupos `^(ab)` e leitura da janela em foco no Linux: não feitos.
