# Decisões técnicas

| Tema | Decisão | Motivo |
|---|---|---|
| Formato | KDBX, compatível com KeePass, KeePassXC, Keepass2Android, KeePassDX e KeePassium | O arquivo é da pessoa e abre em qualquer um deles |
| Plataforma | .NET + Avalonia, com a mesma interface no computador e no Android | Um só código de tela |
| Criptografia | Nunca própria: KDBX, cifras, Argon2 e merge vêm do KeePassLib | Código já usado e revisado por muita gente |
| PWA | Descartado | No Android não pode ser serviço de autofill e exige confiar em quem hospeda o código |
| "Banco atual" | Não existe: busca e autofill consultam todos os bancos abertos | É o motivo de existir do Kavra |

## Pacote KDBX

Escolhido: **KeePassLib.Standard 2.57.1** (GPL-2.0-or-later), port não oficial do KeePassLib. Verificado com testes e com o
`keepassxc-cli`: KDBX 4 com Argon2id, arquivo-chave `.keyx` e merge (`PwDatabase.MergeIn` com `Synchronize`), inclusive com
gravação concorrente do KeePassXC sem perder entradas. Reimplementações novas do formato foram descartadas (criptografia sem
histórico de revisão).

Riscos conhecidos:

- O port tem um mantenedor só e está atrás da versão oficial. O uso do KeePassLib fica isolado em `Vault.Core`
  (`Kdbx/KdbxSerializer.cs` e `VaultManager`), para poder trocar de port sem mexer na interface.
- Dependências transitivas com CVE são fixadas em versões corrigidas em `Directory.Packages.props`.

## Outros programas como referência

O Keepass2Android (GPL) foi **lido como referência de comportamento** (autofill, associação de apps e sites). Nenhum código foi
copiado; o que é igual são convenções de formato de dados (`KP2A_URL_n`, `otp`, `TimeOtp-*`, `androidapp://`).

## Authy

O Kavra não importa do Authy: ele não tem exportação oficial, e os caminhos não oficiais exigem registrar um dispositivo falso na
conta. O caminho seguro é recadastrar a verificação em duas etapas de cada serviço, mantendo o Authy até conferir os códigos.
