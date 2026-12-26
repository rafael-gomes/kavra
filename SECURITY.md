# Política de segurança

O Kavra guarda segredos, então relatos de vulnerabilidade são levados a sério e tratados com prioridade.

## Versões com suporte

Correções de segurança entram na versão mais recente publicada; versões anteriores
não recebem correções.

| Versão | Suporte |
|---|---|
| Última versão publicada | sim |
| Anteriores | não |

## Como relatar uma vulnerabilidade

**Não abra uma issue pública** nem divulgue o problema antes da correção.

1. Use o **relato privado de vulnerabilidades do GitHub**: na página do repositório, aba **Security → Report a vulnerability**.
2. Descreva o que acontece, a versão e o sistema (Linux, Windows ou Android), e os passos para reproduzir.
3. Se puder, sugira uma correção.

**Nunca envie um banco `.kdbx` real, senhas, arquivos-chave ou tokens.** Para reproduzir um problema, crie um banco novo só
para isso (os de `samples/` servem de exemplo) com dados de mentira.

## O que esperar

- Confirmação do recebimento em até **7 dias**.
- Uma avaliação inicial e, se confirmada, um plano de correção; você é mantido informado.
- Depois da correção, a divulgação é coordenada com você, com crédito no [CHANGELOG](CHANGELOG.md) se você quiser.

## Escopo

Interessam, por exemplo: vazamento de senha mestra, de chaves ou de conteúdo de entradas (em disco, memória, log, área de
transferência ou mensagens de erro), falhas no merge ou na gravação que corrompam ou percam dados, contornos do bloqueio e da
biometria, falhas no autofill e no auto-type que preencham no destino errado, e problemas nos instaladores.

Fora do escopo: vulnerabilidades nas bibliotecas de terceiros (relate aos autores delas; avise-nos se afetarem o Kavra),
ataques que exigem acesso físico com o aparelho já desbloqueado e o app aberto, e a ausência de assinatura de código nos
instaladores (é uma pendência conhecida).

## Princípios que o projeto segue

Sem criptografia própria (KDBX, cifras, Argon2 e merge vêm do KeePassLib); senha mestra nunca em disco sem o Keystore;
buffers de senha zerados após o uso; nada sensível em log, erro ou commit; gravação sempre condicional. Mais detalhes em
[README.md#segurança](README.md#segurança).
