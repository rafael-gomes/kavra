# Autofill e biometria (Android)

> No macOS o desbloqueio por Touch ID tem outro desenho (senha no Keychain atrás do `LAContext`): ver docs/macos.md.

## Ativar o autofill
1. Android: **Configurações → Gerenciamento geral → Senhas e preenchimento automático →
   Serviço de preenchimento automático → Kavra**. (Só um serviço fica ativo; para voltar ao
   Keepass2Android, escolha-o de novo no mesmo lugar.)
2. Chrome: **Configurações → Serviços de preenchimento automático → "Preencher automaticamente usando
   outro serviço"**, e reinicie o Chrome.

## Como funciona
- Ao tocar num campo de login, o Android pede sugestões ao `KavraAutofillService`.
- Bancos abertos: até 5 entradas de **todos os bancos abertos** que combinam com o site (domínio,
  incluindo subdomínios) ou com o app (`androidapp://pacote` na URL da entrada, ou o nome do app no título).
  Tocar numa sugestão preenche direto.
- Sempre há um item extra: "Desbloquear Kavra" (bancos fechados), "Buscar no Kavra" (nada combinou)
  ou "Outra conta…". Ele abre o app (`AutofillAuthActivity`) no modo **escolher conta**: pede a biometria
  (desbloqueia todos os bancos cadastrados de uma vez), já busca pelo site/app, e tocar numa entrada devolve
  usuário e senha ao app de origem. Voltar cancela.
- **Bloqueio automático**: 5 minutos em segundo plano bloqueiam todos os bancos (o autofill verifica antes de sugerir).
- Não preenche o próprio Kavra. 
## Sugestões na faixa do teclado (Android 11+)
- Com a opção ligada em Configurações, as mesmas contas sugeridas aparecem também como chips acima do teclado
  (`InlineSuggestions.cs`, androidx.autofill v1). O teclado diz quantas cabem e o estilo; se não suporta o formato
  v1, ou algo falha, só a lista normal do autofill é usada (nunca quebra o preenchimento).
- Depende do teclado (Gboard e Samsung Keyboard suportam; outros podem não). Precisa de teste no aparelho.

## Associar app/site à entrada
- No modo "escolher conta" há a opção **"Lembrar esta conta para <app/site>"** (marcada por padrão). Ao tocar numa
  entrada, o endereço do formulário (`androidapp://pacote` ou `https://site`) é associado a ela e, da próxima vez,
  o autofill já sugere essa conta direto. A gravação roda em segundo plano.
- Onde fica no arquivo (compatível com o Keepass2Android): no campo **URL**, se estiver vazio; senão em campos
  extras **`KP2A_URL_1`, `KP2A_URL_2`…**. O campo URL e os extras valem igualmente na busca.
- App: o pacote tem de ser exato (`androidapp://com.x` não casa `com.x.beta`). Site: host igual ou domínio pai.
- No formulário da entrada, **"Apps e sites associados"** permite adicionar (nome do pacote, ex. `com.nubank.app`,
  ou site) e remover; o detalhe mostra "Também usada em".

## Salvar senha
- Ao enviar um formulário de login (ou a tela de login sumir), o Android avisa o serviço (`OnSaveRequest`) e
  mostra o aviso de salvar. Confirmando, abre o app (`AutofillSaveActivity`), que desbloqueia se preciso
  (biometria ou senha) e mostra o formulário de entrada já preenchido (título = site/app, usuário, senha, endereço).
- Se já existe entrada do mesmo site/app com o mesmo usuário, o formulário é de **atualização** da senha dela
  (sem duplicar); se a senha é igual à salva, não pergunta nada.
- A senha capturada passa por um campo estático do processo (não por extras de Intent) e é consumida uma vez.
- Exige Android 9+ (a API que abre a tela de confirmação). Não salva a partir do próprio Kavra.

## Biometria (digital e/ou rosto)
- No formulário "Abrir banco": **Lembrar com biometria (digital ou rosto)** vem marcado quando o aparelho tem
  biometria cadastrada. Ao abrir com a senha, o Android pede a biometria uma vez para confirmar.
- Depois: tocar no recente já pede a biometria; na tela inicial, **"Desbloquear N bancos com biometria"** abre
  todos com um único toque. "Usar senha" no prompt volta para a senha digitada.
- Remover um banco dos **Recentes** apaga também a senha guardada dele.

### Os dois modos (escolha por banco ao cadastrar)
| | Padrão (digital ou rosto) | "Só digital" |
|---|---|---|
| Aceita | digital e rosto (o que estiver cadastrado no Android) | só biometria forte (digital) |
| Chave no Keystore | AES-GCM, só funciona com o aparelho desbloqueado | AES-GCM, só funciona 15 s após uma digital válida |
| Nova digital/rosto cadastrado | continua valendo | chave invalidada: pede a senha uma vez |
| Por quê | o rosto da Samsung é biometria "Classe 2" (fraca), e o Android não deixa prender uma chave do Keystore a biometria fraca | máxima segurança |

Nos dois modos a senha mestra fica **cifrada pelo Android Keystore** (nunca em texto puro) e nada sai do
aparelho. Se a senha do banco mudar em outro dispositivo, a guardada falha, é apagada e o app pede a nova.
