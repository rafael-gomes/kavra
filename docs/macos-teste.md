# Roteiro de teste no macOS

Para quem tiver um Mac (macOS 13 ou mais novo, Apple Silicon ou Intel). O código do macOS nunca rodou em hardware real; este
roteiro valida tudo, na ordem em que um defeito atrapalha os passos seguintes. Contexto técnico: [macos.md](macos.md).

**Regras (as mesmas do projeto):** use **só os bancos de teste** (`samples/`), nunca o seu `.kdbx` de verdade. Não cole senhas,
conteúdo de entradas nem o resultado de `security ... -w` em mensagens. Cada passo tem o **esperado**; se não bater, anote
o passo, o que apareceu e o log (seção 9) e devolva por escrito.

Bancos de teste: `samples/pessoal-teste.kdbx` (senha `teste-pessoal`) e `samples/compartilhado-teste.kdbx` (senha
`teste-compartilhado` + keyfile `samples/compartilhado-teste.keyx`). Copie a pasta `samples/` para o Mac (ou clone o repositório).

---

## 0. Preparar o Mac
1. Instale as ferramentas de linha de comando do Xcode: `xcode-select --install`.
2. Instale o **.NET 10 SDK** (https://dotnet.microsoft.com/download; ou `brew install --cask dotnet-sdk`). Confira: `dotnet --version` (10.x).
3. Clone o repositório e entre na pasta (`git clone <url> && cd kavra`).
4. Anote o modelo do Mac (Apple Silicon/Intel), a versão do macOS (Menu  > Sobre este Mac) e se **tem Touch ID** (sem ele, pule a seção 6).

## 1. Compila e os testes automáticos passam no Mac
```bash
dotnet build Kavra.Desktop.slnf
dotnet test Kavra.Desktop.slnf
```
**Esperado:** build sem erro e todos os testes verdes (≈ 340). Falhas aqui já indicam diferença de plataforma:
mande o nome do teste e a mensagem. (`KeychainSecretStoreTests.TryCreate_fora_do_macOS...` termina sem checar nada no Mac: é normal.)

## 2. Rodar direto do código (mais rápido que gerar o pacote)
```bash
dotnet run --project App.Desktop
```
**Esperado:** a janela do Kavra abre, com ícone no Dock. Se abrir e fechar na hora, anote o que o terminal imprimiu e siga para a seção 9.
Pode testar as seções 3 a 8 assim; depois repita a 3 e a 4 com o pacote (seção 10).

## 3. Abrir e usar um banco (sem Keychain ainda)
1. **Abrir banco** → escolha `samples/pessoal-teste.kdbx` → senha `teste-pessoal`. **Esperado:** a lista de entradas aparece.
2. Abra uma entrada, copie a senha (botão ou **Ctrl+Shift+C**) e cole em outro app. **Esperado:** colou; depois de alguns
   segundos a área de transferência é limpa.
3. Abra o segundo banco (`compartilhado-teste.kdbx`, senha + keyfile). **Esperado:** os dois ficam abertos; a busca acha entradas dos dois.
4. Crie uma entrada, edite, exclua. Feche e reabra o banco. **Esperado:** as mudanças persistem. *(Faça numa cópia do arquivo, não no original de `samples/`.)*
5. **Atenção aos atalhos:** hoje a interface usa **Ctrl** (Ctrl+B, Ctrl+Shift+C...) e não **Cmd**; anote o que acha estranho
   (Cmd+Q fecha? Cmd+, abre Configurações? Cmd+C/V funcionam nos campos?).

## 4. Keychain
1. Em **Configurações**, ligue a opção de guardar dados no cofre do sistema/cópias offline, se houver; abra um banco do **Dropbox** ou
   use "lembrar" de algo que grave segredo (a forma mais simples é a seção 6). Se tiver como conectar o Dropbox (seção 8), a conexão grava o token.
2. Abra o app **Acesso às Chaves** (Keychain Access) → busque por `Kavra`. **Esperado:** itens com serviço `Kavra`
   (conta com o nome da chave ou `hex:...`; o rótulo começa com `Kavra:`).
3. O macOS pode perguntar se o Kavra pode usar o item. Escolha **Sempre permitir**. **Anote** se perguntou e quantas vezes.
4. Feche e reabra o Kavra. **Esperado:** o segredo continua lá (Dropbox continua conectado) sem pedir de novo.
5. No terminal: `security find-generic-password -s Kavra` (**sem** `-w`). **Esperado:** mostra os atributos do item; o conteúdo da senha não deve ser colado em lugar nenhum.
6. Use **Desconectar o Dropbox deste dispositivo**. **Esperado:** o item some do Acesso às Chaves.

## 5. Dados e pasta de configuração
`ls ~/Library/Application Support/Kavra`. **Esperado:** arquivos de configuração e recentes (e `browser.sock` com a integração do navegador ligada).
Confira que **não** existe senha em texto puro nesses arquivos (`quickunlock.json` só tem nomes de bancos e `true/false`).

## 6. Touch ID (só em Mac com Touch ID e digital cadastrada)
| # | Ação | Esperado |
|---|---|---|
| 6.1 | Abra o `pessoal-teste.kdbx` com a senha, com **Lembrar com biometria (digital ou rosto)** marcado (no Mac vale o Touch ID) | Aparece o pedido do **Touch ID** ("Ativar o desbloqueio rápido deste banco"); ao aprovar, o banco fica cadastrado |
| 6.2 | Feche o banco e toque no recente | Pede Touch ID e abre **sem digitar a senha** |
| 6.3 | Cadastre também o segundo banco; na tela inicial use **Desbloquear N bancos com biometria** | **Um único** pedido de Touch ID abre os dois |
| 6.4 | Cancele o pedido (Esc ou "Cancelar") | Nada abre, sem erro nem fechamento do app; dá para digitar a senha |
| 6.5 | Errar a digital várias vezes | O sistema cai para a senha do Mac (modo padrão); recusar mantém o banco fechado |
| 6.6 | Cadastre um banco no modo **só biometria** (opção **Só digital (mais seguro...)**; no Mac significa só Touch ID) | O pedido **não** oferece a senha do Mac (só o dedo) |
| 6.7 | Apague o item `quickunlock:...` no Acesso às Chaves e tente desbloquear | O app avisa que o cadastro não vale mais (banco "invalidado") e pede a senha |
| 6.8 | Remova o desbloqueio do banco | Some de `quickunlock.json` e do Acesso às Chaves |

**Se o app fechar sozinho no 6.1:** é o trecho mais arriscado (o bloco do Objective-C do `evaluatePolicy`). Pegue o relatório de crash (seção 9) e envie.
Sem Touch ID ou sem digital cadastrada, **esperado:** a opção de lembrar com biometria não aparece (ou aparece a dica de cadastrar uma digital).

## 7. Auto-type
Prepare um alvo: abra o **TextEdit** (Formato → Criar texto simples) ou um navegador numa página de login.
1. **Permissão:** abra uma entrada e clique em **Digitar**. **Esperado (1ª vez):** o macOS mostra o aviso de Acessibilidade e o app diz para permitir.
   Vá em **Ajustes do Sistema → Privacidade e Segurança → Acessibilidade**, ligue o **Kavra** (ou o Terminal, se estiver rodando por `dotnet run`).
   **Anote** se foi preciso fechar e abrir o Kavra de novo.
2. Clique em **Digitar** e, durante a contagem, clique no TextEdit. **Esperado:** `usuário`, Tab, senha, Enter aparecem. Confira que a senha **não** saiu como atalho nem com letras trocadas.
3. Teste uma entrada com acentos e símbolos na senha (`ção`, `ñ`, `€`, `!@#$%`). **Esperado:** saem exatamente como estão.
4. Sequência própria com `{TAB}`, `{ENTER}`, `{DELAY 500}`, `{F1}`. **Esperado:** cada tecla faz o seu efeito.
5. `^a` (Ctrl+A) e `%a` (Option+A) em uma sequência. **Esperado:** Ctrl+A vai para o início da linha no TextEdit; Option+A digita `å` ou age como atalho. Um caractere como `ç` com `^` dá **erro claro**, sem digitar nada.
6. **Atalho global ⌃⌥A** (Control+Option+A) com o Kavra em segundo plano e o navegador numa página de login:
   - Uma só entrada combina com a janela → digita direto.
   - Mais de uma, ou nenhuma → o Kavra abre para você **escolher a conta**, depois digita.
   **Esperado:** nenhuma tecla vaza como atalho mesmo segurando Control+Option ao disparar. Se o atalho não responder, anote se outro app usa ⌃⌥A.
7. Confira a **leitura da janela**: com o Safari/Chrome numa página cujo título contém o nome da entrada, o auto-type escolhe essa entrada sozinho.
8. Teste em um **campo de senha** (página de login): a digitação funciona? (alguns apps bloqueiam eventos sintéticos.)

## 8. Dropbox (precisa do App key em `secrets.props`, ou use "colar código")
1. Use **Conectar Dropbox**. **Esperado:** o navegador abre, você autoriza e o app volta conectado (redirect `http://localhost:53682/dropbox-callback`, cadastrado no console do Dropbox).
2. Abra um banco de teste que esteja no Dropbox, edite uma entrada e salve. **Esperado:** grava e sincroniza.
3. Feche e reabra o app. **Esperado:** continua conectado (token no Keychain, seção 4).

## 9. Se algo falhar: o que enviar
- **O que fazer e o que viu** (passo do roteiro + mensagem na tela; foto/captura se ajudar).
- **Saída do terminal** quando rodou por `dotnet run` (copie as últimas linhas).
- **Relatório de crash** (se o app fechou sozinho): abra `~/Library/Logs/DiagnosticReports/` e pegue o arquivo `Kavra-*.ips` mais recente (ou o `dotnet-*.ips`). No Finder: Ir → Ir para a Pasta.
- **Log do sistema** dos últimos minutos: `log show --last 5m --predicate 'process == "Kavra" OR process == "dotnet"' > ~/Desktop/kavra-log.txt`.
- Versão do macOS, modelo do Mac e a versão do Kavra (Configurações mostra versão e "build").
**Não envie** o conteúdo dos bancos nem o resultado de `security ... -w`.

## 10. O pacote (.app/.dmg)
Só depois das seções acima (ou em paralelo, por quem tem o Mac):
```bash
./packaging/empacotar.sh macos      # -> pacotes/Kavra-<versão>-macos-<arm64|x64>.dmg (+ .sha256)
shasum -a 256 -c pacotes/Kavra-*-macos-*.dmg.sha256
```
1. Abra o `.dmg`, arraste **Kavra.app** para **Aplicativos**.
2. Primeira abertura (assinatura ad-hoc, sem notarização): o macOS recusa com "não foi possível verificar". Faça **clique direito no Kavra → Abrir → Abrir**,
   ou **Ajustes do Sistema → Privacidade e Segurança → "Abrir mesmo assim"**. (Alternativa: `xattr -dr com.apple.quarantine /Applications/Kavra.app`.)
3. **Esperado:** o app abre com o ícone novo (cofre, índigo e âmbar) no Dock e no Finder; **Configurações** mostra a versão e o build.
4. Repita as seções 3, 4 e 6 pelo `.app`. Na 7, a permissão de Acessibilidade vale para o **Kavra.app** (não mais para o Terminal), e como a assinatura ad-hoc muda a cada
   build, ela pode precisar ser refeita (remova o Kavra da lista e adicione de novo) a cada pacote novo.
5. Confira a assinatura: `codesign --verify --deep --strict --verbose=2 /Applications/Kavra.app` (**esperado:** "valid on disk" e "satisfies its Designated Requirement"),
   e `file /Applications/Kavra.app/Contents/MacOS/Kavra` (arquitetura certa: `arm64` ou `x86_64`).
6. Remover: arraste o app para o Lixo. Os dados em `~/Library/Application Support/Kavra` **ficam** (apague à mão para um teste limpo).

## 11. Navegador (opcional, depois do resto)
Extensão ainda sem loja. Pasta no pacote: `Kavra.app/Contents/Resources/extensao-navegador`; em `dotnet run`, `extensao-navegador/` do repositório.
1. **Configurações → Navegador → Permitir que a extensão do navegador peça contas ao Kavra** **Esperado:** cria `~/Library/Application Support/Google/Chrome/NativeMessagingHosts/<host>.json` (e os dos outros navegadores instalados; Firefox em `.../Mozilla/NativeMessagingHosts`). Confira com `ls` e abra o JSON: o campo `path` aponta para `.../Kavra/native-host.sh`, que existe e é executável.
2. Chrome: `chrome://extensions` → modo desenvolvedor → **Carregar sem compactação** → a pasta da extensão. Reinicie o navegador.
3. Clique no ícone do Kavra → **Parear** → confirme o código de 6 dígitos no app. **Esperado:** pareia; o popup lista os logins do site aberto; **Preencher** funciona.
4. Com o Kavra fechado, o popup deve avisar que o app está fechado.

## Resultado (preencha e devolva)
```
Mac: ______ (Apple Silicon/Intel)   macOS: ____   Touch ID: sim/não   Kavra (build): ______
1 build/testes:   OK / falhou em: ____
2 dotnet run:     OK / falhou: ____
3 banco:          OK / falhou em: ____
4 Keychain:       OK / falhou em: ____   (perguntou permissão? sim/não)
5 dados:          OK / falhou em: ____
6 Touch ID:       OK / falhou em: ____   (crash? sim/não)
7 auto-type:      OK / falhou em: ____   (reabrir o app foi preciso? sim/não)
8 Dropbox:        OK / não testado / falhou em: ____
10 pacote:        OK / falhou em: ____
11 navegador:     OK / não testado / falhou em: ____
Observações (atalhos Cmd, menu, aparência, desempenho): ____
```
