# Dropbox — configuração (uma vez, pelo desenvolvedor)

> Por que não é "só entrar", como no Keepass2Android? É, para quem usa. O K2A também tem um app
> registrado no Dropbox; o App key dele é embutido na compilação oficial (`GenerateSecrets.targets`).
> Como o Kavra é outro app, ele precisa do próprio registro — feito uma vez por quem compila.
> O KeePassXC nem fala com o Dropbox: ele abre o arquivo da pasta `~/Dropbox` sincronizada pelo cliente
> do Dropbox. Isso já funciona aqui pela opção "Arquivo local".

O Kavra usa OAuth com PKCE: não há senha nem "client secret" no app, só o **App key** (que não é segredo).

## 1. Criar o app no Dropbox
1. Acesse https://www.dropbox.com/developers/apps → **Create app**.
2. **Scoped access** → **Full Dropbox** (o app abre o banco em qualquer pasta, como o Keepass2Android).
   Alternativa mais restrita: **App folder** (só enxerga `Apps/<nome do app>/`); o código funciona com os dois.
3. Nome: algo como `Kavra-<apelido>` (precisa ser único no Dropbox).
4. Aba **Permissions**: marque `files.metadata.read`, `files.content.read`, `files.content.write` → **Submit**.
   (Mude as permissões ANTES de conectar; se mudar depois, desconecte e conecte de novo.)
5. Aba **Settings** → **OAuth 2** → **Redirect URIs**: adicione exatamente
   `http://localhost:53682/dropbox-callback`
6. Copie o **App key** (aba Settings).

O app nasce em modo "Development", com limite de usuários. Para distribuir a mais gente, peça o modo "Production" no console do
Dropbox (confira lá o limite e as regras atuais).

## 2. Embutir o App key na compilação (feito uma vez, por quem compila)
Igual ao Keepass2Android: quem *usa* o app não configura nada; o App key vai dentro do binário.
```bash
cp secrets.props.example secrets.props   # secrets.props é ignorado pelo git
# edite e cole o App key em <DropboxAppKey>
```
Para sobrescrever sem recompilar (testes): variável `KAVRA_DROPBOX_APP_KEY` ou
`~/.config/Kavra/settings.json` com `{ "dropboxAppKey": "..." }`.

## 3. Colocar um banco DE TESTE no Dropbox
Copie `samples/pessoal-teste.kdbx` para qualquer pasta do Dropbox (com App folder: `Dropbox/Apps/<nome do app>/`).
**Não use um banco real** para testar.

## 4. Conectar
Abrir banco → **Dropbox** → **Conectar Dropbox…** → autorize no navegador → navegue pelas pastas e escolha o arquivo → senha.
Da próxima vez, o banco aparece em **Recentes** (abre já na pasta certa, só falta a senha).

## Onde ficam as coisas
| Dado | Onde |
|---|---|
| Refresh token (com Full Dropbox, dá acesso a todos os arquivos do Dropbox) | KWallet/Secret Service via `secret-tool` (rótulo "Kavra: dropbox/refresh-token") |
| Access token (4 h) | Só em memória |
| Lista de recentes (provedor, caminho, keyfile, nome) | `~/.config/Kavra/recent-vaults.json` — sem senhas |
| Senha mestra | Nunca gravada |

"Desconectar" revoga o token no Dropbox e apaga o do KWallet.

## Detalhes técnicos
- Gravação condicional: `files/upload` com `mode=update` + `rev` esperado + `strict_conflict=true`.
  Se outro dispositivo gravou antes, o Dropbox recusa (409 conflict) e o `VaultManager` baixa, mescla e tenta de novo.
- `content_hash` em todo upload: o Dropbox rejeita se o arquivo chegar corrompido.
- Nomes com acento: o cabeçalho `Dropbox-API-Arg` é escapado (`\uXXXX`), como a API exige.
