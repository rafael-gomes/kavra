# Cache offline e configurações

## Cache offline
Vale para bancos que **não** são arquivo local (Dropbox e documentos do Android, como o Google Drive via seletor).

- **O que é guardado:** o próprio arquivo `.kdbx` (já cifrado) mais um JSON com a versão remota e se há alterações
  pendentes. Fica em `~/.config/Kavra/offline` (no Android, a pasta privada do app), com permissão só do dono.
  O nome do arquivo é um hash do provedor+caminho (o caminho não vai para o disco) e **a senha nunca é guardada**.
- **Abrir:** com conexão, baixa e atualiza a cópia. Sem conexão (sem internet, tempo esgotado, sem login no Dropbox,
  documento inacessível) abre a cópia — pede a mesma senha/keyfile — e o banco aparece como
  "Offline · usando a cópia deste aparelho". Se nunca foi aberto com conexão neste aparelho, não há cópia e o erro
  continua sendo o de antes. Senha errada continua sendo senha errada (nunca "cai" para a cópia).
- **Editar offline:** tudo funciona. Ao gravar sem conexão, o estado vai para a cópia como **pendente**
  ("Alterações ainda não enviadas") e o app avisa na mensagem.
- **Sincronizar:** botão **Sincronizar** no cartão do banco, ao voltar o app ao primeiro plano e logo depois de abrir.
  Faz o ciclo de sempre: baixa o remoto, **mescla** (merge do KeePassLib) e envia só se o remoto não mudou.
- **Fechou o app offline com alterações pendentes?** Na próxima abertura com conexão, a cópia pendente é mesclada no
  banco recém-baixado (inclusive com o que outro dispositivo gravou no meio) e enviada.
- **Esquecer um recente** apaga a cópia, **exceto** se houver alterações pendentes (são dados que só existem ali).
- Em Configurações dá para desligar o cache e **apagar as cópias** (com confirmação se houver pendências).
- API: `VaultManager(IOfflineCache)`, `SaveAsync` devolve `SaveOutcome` (`Synced`, `SavedOffline`, `NothingToDo`),
  `OpenVault.IsOffline` / `HasPendingChanges` / `StatusText`.

## Configurações (`UserSettings`, `user-settings.json`)
| Opção | Padrão | Observações |
|---|---|---|
| Bloquear depois de | 5 min | 1, 2, 5, 10, 15, 30 min ou **Nunca** |
| Limpar a área de transferência | 20 s | 10, 20, 30, 60 s ou **Não limpar** (as mensagens deixam de prometer a limpeza) |
| Tema | seguir o sistema | claro / escuro |
| Cache offline | ligado | ver acima |
| Sugestões no teclado | ligado | só aparece no Android 11+ |
| Gerador de senhas | 20 caracteres, todos os tipos | o que for mudado no gerador fica salvo |

Valores inválidos (arquivo editado à mão, versão antiga) são corrigidos ao carregar; arquivo corrompido volta aos padrões.
Atalho no desktop: Ctrl+`,`.
