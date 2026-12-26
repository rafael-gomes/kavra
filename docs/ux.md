# UX — layout adaptativo (desktop e celular)

Base: layouts canônicos do Material 3 / Android (list-detail) e padrões de gerenciadores de senha
(Bitwarden, 1Password, KeePassDX, Proton Pass). Objetivo: **achar e copiar uma senha em ≤ 3 toques**.

## Tamanhos de janela (window size classes)
| Classe | Largura | Layout |
|---|---|---|
| Compacta (celular em pé) | < 600 dp | Uma tela por vez, empilhadas (lista → detalhe), voltar do sistema |
| Média (celular deitado, dobrável) | 600–839 dp | Igual à compacta, com mais respiro |
| Expandida (tablet, desktop) | ≥ 840 dp | Trilho de abas à esquerda; na aba Senhas, lista e detalhe lado a lado |

Ao mudar de classe (girar o celular, redimensionar a janela) o estado é preservado: a entrada aberta continua aberta.

## Abas
No celular, barra embaixo: Senhas · Códigos · Gerador · Bancos · Ajustes. No desktop, trilho à esquerda com as mesmas e a Saúde.
Detalhe, edição e desbloqueio ocupam a tela inteira no celular (sem a barra) e abrem como painel ou diálogo no desktop.

## Telas (compacta)
1. **Bancos** (início): bancos abertos, botão primário "Abrir banco" na parte de baixo (alcance do polegar),
   recentes como cartões de toque único que já levam ao desbloqueio só pedindo a senha.
2. **Desbloquear**: página inteira; origem (Arquivo/Dropbox) como controle segmentado; campo de senha com
   botão mostrar/ocultar; keyfile opcional recolhido; botão "Desbloquear" fixo embaixo, acima do teclado.
   Enter envia. Erro aparece junto ao campo.
3. **Senhas** (lista unificada): barra superior com busca sempre visível (busca é a ação nº 1 em
   gerenciadores de senha), chips de filtro por banco ("Todos", "Pessoal", "Compartilhado") quando há mais de um,
   linhas de 64 dp com avatar (inicial, cor do banco), título, usuário e botão "copiar senha" de 48 dp.
   Tocar na linha abre o detalhe.
4. **Detalhe**: voltar, título, chip do banco; campos em cartões: usuário [copiar], senha •••• [mostrar][copiar],
   site [abrir][copiar], notas. Senha só é lida do banco quando o usuário pede para mostrar/copiar.

## Regras gerais
- Alvos de toque ≥ 48 dp; texto quebra linha, nunca corta; nada de rolagem horizontal.
- Confirmação imediata de cópia com *snackbar* ("Senha copiada · apagada em 20 s"), some em 4 s.
- Edge-to-edge com áreas seguras (barra de status e de gestos) respeitadas; teclado não cobre o botão principal.
  No Android 15+ o `adjustResize` não encolhe mais a janela: a `MainView` reserva a altura do teclado (`InputPane`).
- Campos de senha/código: teclado em **modo senha** (`ContentType=Password`, `IsSensitive`, sem sugestões),
  para o teclado não aprender nem sugerir o que foi digitado. Caminhos: sem sugestões nem maiúscula automática.
- Voltar do sistema: detalhe → lista; desbloquear → tela anterior; lista → sai do app.
- Tema claro/escuro segue o sistema. Ícones: Material Symbols.
- Segurança visível: botão de bloqueio sempre na barra superior; FLAG_SECURE no Android.
