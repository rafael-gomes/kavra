# Senha mestra, keyfile e criptografia (KDF)

Acesso: **Configurações → Senha e criptografia dos bancos → (banco)**. Só para bancos abertos.

## Trocar a senha mestra / keyfile
- Pede a **senha atual** (comparação em tempo constante), a senha nova e a confirmação. Um banco só com keyfile não pede a atual.
- **Keyfile:** manter, remover (passa a abrir só com a senha, exige senha nova), usar outro ou **gerar um novo**
  (criado pelo KeePassLib e **salvo no lugar que você escolher antes** de ser usado; sem ele o banco não abre).
- Depois da troca: os **Recentes** apontam para o keyfile novo (ou para nenhum) e a **biometria** do banco é regravada
  com a senha nova (um toque na biometria, no mesmo modo "digital/rosto" ou "só digital"); se você cancelar, ela fica
  desativada até desbloquear de novo com a senha.
- **Bancos remotos (Dropbox/Drive):** a troca só vale **depois de enviada**. O banco precisa estar online e sem alterações
  pendentes; sem conexão a troca é **recusada e desfeita** (nunca fica uma chave nova só neste aparelho nem na cópia offline).
  Se outro aparelho gravou no meio, o arquivo remoto (ainda com a chave antiga) é aberto com ela só para mesclar, e o
  resultado é enviado já com a chave nova. Os **outros aparelhos** passam a pedir a senha nova (e o keyfile novo).
- `VaultManager.ChangeMasterKeyAsync`: tudo-ou-nada. Valida antes, reaproveita o keyfile atual quando mantido e restaura a
  chave anterior se não conseguir gravar.

## KDF (derivação da chave)
- Mostra os valores atuais (algoritmo · memória · passagens · threads). Bancos novos do app usam Argon2id,
  **64 MiB, 2 passagens, 2 threads** (padrão do KeePassLib; acima do mínimo recomendado pela OWASP).
- Ajustável: Argon2id/Argon2d, memória (16 MiB–1 GiB), passagens (1–100) e threads (1–16). O valor atual de um banco
  vindo de outro programa sempre aparece na lista. Limites do núcleo: 8 MiB–1 GiB, 1–1000 passagens, 1–32 threads.
- **Medir o tempo** deriva a chave neste aparelho com os valores escolhidos (sem alterar o banco) para você ver quanto o
  desbloqueio vai demorar; **Padrão do app** seleciona os valores iniciais; **Aplicar** grava (e sincroniza).
- Memória ≥ 256 MiB avisa: pode ser lenta ou falhar em celulares com pouca RAM.
- Banco em **AES-KDF** (formato antigo): aplicar converte para Argon2.
