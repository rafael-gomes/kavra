# Detalhe completo da entrada

Tudo abaixo vem do KDBX/KeePassLib; nada de criptografia própria.

| Item | Onde fica no arquivo | Observações |
|---|---|---|
| Campos personalizados | strings da entrada (protegidos ficam cifrados em memória) | nomes reservados (Title, UserName, Password, URL, Notes, otp, TimeOtp-*, KP2A_URL*) não podem ser usados; valor protegido só é lido ao mostrar/copiar |
| Tags | `Tags` | separadas por vírgula no formulário; a busca já olhava as tags |
| Validade | `Expires` + `ExpiryTime` | aviso em vermelho se vencida ou a menos de 30 dias |
| TOTP | campo protegido `otp` (`otpauth://totp/...`) | lê também `TimeOtp-Secret-Base32` (KeePass/TrayTOTP). Código = HOTP do KeePassLib com contador = tempo/período (RFC 6238, testado com os vetores oficiais). Só SHA-1 |
| HOTP | campo protegido `otp` (`otpauth://hotp/...&counter=N`) | “Gerar próximo código” usa o contador, avança-o e grava o banco (RFC 4226, só SHA-1). Não vai para o navegador nem para o auto-type. |
| Anexos | binários da entrada (cifrados no arquivo) | adicionar = seletor de arquivos; salvar = "salvar como"; limite de 20 MB |
| Histórico | `History` | versões anteriores; copiar a senha antiga e restaurar (a versão atual também vai para o histórico) |
| Grupos | árvore de grupos | caminho no detalhe; seletor no formulário move a entrada; dá para criar grupo ali; a lixeira não é destino |

## Grupos: navegar e gerenciar (pensado para ~100+ grupos)
**Modelo.** Tocar num banco ou grupo "entra" nele, como numa pasta. A lista mostra, de cima para baixo: o **caminho tocável**
(`pessoal › Redes › Dev`, com ← para subir e ⋮ para o grupo atual), as **subpastas** (com a contagem de entradas) e as
**entradas daquele nível**. "Incluir subgrupos" mostra também tudo o que está abaixo.
- **Como entrar:** tocar no cartão do banco (tela Bancos), no botão de pastas da barra da lista, numa subpasta, ou num
  trecho do caminho. **Voltar** (do sistema ou Esc) sobe um nível; na raiz do banco, sai do modo pastas.
- **Busca é global:** ao digitar, procura em todos os grupos (e mostra de qual grupo é cada entrada, na linha); as pastas
  somem enquanto há texto e voltam ao limpar. Trocar o chip de banco ou entrar no autofill também sai do modo pastas.
- **Gerenciar sem sair da lista:** ⋮ do grupo atual (topo) ou ⋮ de uma subpasta → **Novo subgrupo** (já pede o nome),
  **Renomear** (F2 no grupo atual), **Mover**, **Excluir** (confirma; vai para a lixeira do banco). Se você exclui o grupo
  em que está, fica no pai. A raiz só aceita "Novo subgrupo". Tudo grava o banco na hora.
- **Seletor de grupo com busca** (tela cheia no celular, diálogo no desktop) para **mover grupo**, **mover entrada**
  (botão "Mover" no detalhe) e escolher o **grupo no formulário**. Sem texto: os usados há pouco e a árvore; com texto:
  acha sem acento e sem diferenciar maiúsculas, nome primeiro e depois pelo caminho. Não oferece o próprio grupo nem os
  descendentes dele, nem a lixeira.
- **Mover não é editar:** mover grupo/entrada (inclusive trocando só o grupo no formulário) não gera histórico.
- **Desktop:** além da lista em pastas, o painel esquerdo mantém a **árvore** de todos os bancos (só aparece no layout
  expandido), agora com um campo **"Filtrar grupos"** (lista plana dos que casam, com o caminho embaixo). O celular não
  mostra a árvore: ela virou a navegação pela lista.
- **Não feito ainda:** arrastar e soltar (entradas/grupos) no desktop, seleção múltipla de entradas e toque longo na pasta
  (os comandos existem no ViewModel; a interface usa o ⋮).

## Regras de edição
- `EntryEdit` usa "null = não mexer" nos campos opcionais; listas (campos, anexos, tags, endereços extras) **substituem** a lista inteira.
- A edição é validada antes de qualquer alteração (tudo-ou-nada) e só gera histórico se algo mudou.
- Ao criar uma entrada não há histórico.

## TOTP na tela
O código aparece em dois blocos, com barra e contagem regressiva, e se renova sozinho (timer de 1 s só enquanto a entrada
está aberta; desselecionar ou bloquear para o timer). Copiar usa a limpeza automática da área de transferência.
