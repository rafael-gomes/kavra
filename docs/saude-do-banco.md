# Saúde do banco e verificação de vazamentos

## Relatório de saúde (local)
`VaultManager.AnalyzeHealth(vaultId?)` olha todas as entradas (menos a lixeira) de um banco ou de todos os abertos:

| Tipo | Regra |
|---|---|
| `EmptyPassword` | entrada sem senha |
| `Weak` | entropia estimada < `VaultManager.WeakBelowBits` (60 bits; `QualityEstimation` do KeePassLib) |
| `Reused` | mesma senha em 2+ entradas (inclusive entre bancos); comparação por SHA-256 em memória |
| `Expired` | validade da entrada já passou |

Nada sai do aparelho. Buffers de senha são zerados depois do uso; o relatório nunca carrega senhas.

## Vazamentos (Have I Been Pwned, k-anonimato)
`VaultManager.FindBreachedAsync(IPwnedRangeSource, vaultId?, progress?, ct)`:
1. calcula o SHA-1 de cada senha (exigência do protocolo do HIBP; não é criptografia nossa);
2. agrupa por prefixo de 5 caracteres e faz **uma consulta por prefixo** (`GET /range/{prefixo}`);
3. compara o sufixo localmente. Só o prefixo sai do aparelho; a senha e o hash completo nunca.

`PwnedPasswordsClient` envia `Add-Padding: true` (linhas falsas com contagem 0, ignoradas) e um User-Agent genérico (`Kavra/0.1`).
Erros de rede sobem como `HttpRequestException` para a interface tratar.

**Decisões:** desligado por padrão, só roda quando o usuário pede, depois de um aviso dizendo que prefixos de hash vão para
`api.pwnedpasswords.com`.

## Tela
Configurações → "Saúde dos bancos" (uma linha por banco e "Todos os bancos" quando há 2+). `MainViewModel.Health.cs` + `Views/HealthView.axaml`
(página no celular, diálogo no desktop; voltar/Esc fecha e volta às configurações). Mostra um resumo, a seção "Senhas vazadas" e uma linha por
entrada com os problemas juntos ("Senha repetida em 2 entradas · Senha fraca"); tocar na linha abre a entrada. A seção de vazamentos só existe
se `AppServices.Pwned` estiver preenchido; "Verificar vazamentos" mostra o aviso de privacidade e só consulta depois de "Continuar e verificar".
Sem conexão, mostra o erro e deixa tentar de novo.

## Estado
- Núcleo, tela e testes (`HealthTests`, `MainViewTests.Saude_*`): feitos.
- Validado em aparelho Android real.
