# Nilo: especificação de implementação (v0.1.0)

> Este documento é a fonte de verdade. Lê-o até ao fim antes de escrever código.
> Se algo for ambíguo ou impossível, para e pergunta. Não inventes requisitos.

## 1. Produto

O Nilo vigia tarefas automáticas (scripts, importações, sincronizações) e avisa quando uma:

- falha;
- não corre dentro do prazo;
- termina "com sucesso", mas sem registos ou com muito menos do que o habitual.

```bash
nilo run --task import-customers -- python import.py
```

### Fora do âmbito da v0.1.0

Multiempresa, gestão de utilizadores, agendamento de tarefas, recolha de logs, IA, Kubernetes e integrações além de um webhook genérico. Não criar código nem abstrações "para o futuro".

## 2. Stack

| Componente | Tecnologia |
|---|---|
| API, painel, monitor | C#, .NET 10, ASP.NET Core (Minimal APIs + Razor Pages) |
| Persistência | SQL Server, EF Core com migrações |
| Agente | Go (versão estável atual), apenas biblioteca padrão |
| Testes | xUnit, Testcontainers, `go test` |
| Entrega | Docker Compose, GitHub Actions |

Código, commits, README e interface em **inglês**.

## 3. Arquitetura

```mermaid
flowchart LR
    C[Comando vigiado] -->|stdout e exit code| A[Agente nilo - Go]
    A -->|POST /api/v1/runs| W[Nilo.Web]
    W --> D[(SQL Server)]
    M[Monitor em background] --> D
    O[Envio de alertas] --> D
    O -->|webhook| H[Teams / Slack / outro]
    U[Browser] --> W
```

`Monitor` e `Envio de alertas` são `BackgroundService` dentro de `Nilo.Web`. A v0.1.0 assume **uma única instância**.

## 4. Estrutura do repositório

```
nilo/
├── .github/            workflows/ci.yml, dependabot.yml, templates de PR e issues
├── agent/              módulo Go: cmd/nilo, internal/{runner,report}
├── src/
│   ├── Nilo.Domain/          regras puras, sem dependências externas
│   ├── Nilo.Infrastructure/  EF Core, migrações, webhook
│   └── Nilo.Web/             endpoints, páginas, background services
├── tests/
│   ├── Nilo.Domain.Tests/
│   └── Nilo.IntegrationTests/
├── docs/               architecture.md, api.md
├── .editorconfig  .gitignore  .env.example  docker-compose.yml
├── Directory.Build.props  Directory.Packages.props  Nilo.sln
└── README.md  LICENSE (MIT)  CONTRIBUTING.md  SECURITY.md
```

Dependências: `Web -> Infrastructure -> Domain`. O `Domain` não referencia nada.

## 5. Modelo de dados

| Tabela | Campos |
|---|---|
| `Tasks` | Id, Name (único), IntervalMinutes?, GraceMinutes, ZeroTolerance?, MinRatio?, WarnExitCodes, Status, CreatedAt, LastCompletedAt?, ZeroStreak, RowVersion |
| `Runs` | Id (UUID gerado pelo agente), TaskId, StartedAt, FinishedAt, ExitCode, Records? |
| `Alerts` | Id, TaskId, FromStatus, ToStatus, Reason, CreatedAt, SentAt?, Attempts, NextAttemptAt |

- Índice em `Runs (TaskId, FinishedAt DESC)`.
- Datas sempre em UTC (`DateTimeOffset`). Usar `TimeProvider`, nunca `DateTime.Now`.
- Execução, novo estado e alerta são gravados **na mesma transação** (padrão *outbox*).

## 6. Regras de avaliação

A avaliação é uma **função pura** no `Domain`: recebe tarefa, execução, histórico e hora atual; devolve estado e motivo. A primeira regra que se aplicar ganha.

| Ordem | Condição | Estado |
|---|---|---|
| 1 | Exit code em `WarnExitCodes` | `Warning` |
| 2 | Exit code diferente de 0 | `Failing` |
| 3 | `Records = 0` e `ZeroStreak > ZeroTolerance` | `Failing` |
| 4 | `Records` < `MinRatio` × mediana das últimas 10 execuções saudáveis com registos (mínimo 5) | `Warning` |
| 5 | Restantes casos | `Healthy` |

O monitor corre a cada 60 s e passa a `Missing` quando `agora > (LastCompletedAt ?? CreatedAt) + IntervalMinutes + GraceMinutes`.

- `ZeroTolerance` é o número de execuções a zero aceites. `null` desliga a regra.
- `ZeroStreak` aumenta com `Records = 0`, volta a zero com `Records > 0` e não muda se não houver contagem ou se a execução falhar.
- Um exit code em `WarnExitCodes` não atualiza `LastCompletedAt`.
- `IntervalMinutes = null` desliga o estado `Missing`.
- Uma execução mais antiga do que a última processada é guardada, mas não altera o estado.

### Estados

```mermaid
stateDiagram-v2
    [*] --> Pending

    Pending --> Healthy: execução saudável
    Pending --> Warning: aviso
    Pending --> Failing: falha
    Pending --> Missing: prazo excedido

    Healthy --> Warning: aviso
    Healthy --> Failing: falha
    Healthy --> Missing: prazo excedido

    Warning --> Healthy: execução saudável
    Warning --> Failing: falha
    Warning --> Missing: prazo excedido

    Failing --> Healthy: execução saudável
    Failing --> Warning: aviso
    Failing --> Missing: prazo excedido

    Missing --> Healthy: execução saudável
    Missing --> Warning: aviso
    Missing --> Failing: falha
```

**Alertas:** só quando o estado muda (nunca repetidos). Alertar ao entrar em `Warning`, `Failing` ou `Missing`, e na recuperação para `Healthy` (exceto a partir de `Pending`). Reenvio com *backoff* exponencial, no máximo 5 tentativas.

## 7. API

Autenticação: `Authorization: Bearer <NILO_API_KEY>`. Comparação em tempo constante. Erros em `application/problem+json`.

| Método e rota | Função |
|---|---|
| `POST /api/v1/runs` | Regista uma execução. Cria a tarefa se não existir |
| `GET /api/v1/tasks` | Lista tarefas e estados |
| `PUT /api/v1/tasks/{name}` | Cria ou configura as regras |
| `GET /api/v1/tasks/{name}/runs` | Histórico paginado (máx. 100) |
| `GET /health` | Estado da aplicação e da base de dados (sem autenticação) |

```json
{
  "runId": "4f0c2a9e-6b1d-4c57-9a3e-2d7f1b8c5e10",
  "task": "import-customers",
  "startedAt": "2027-01-10T02:00:00Z",
  "finishedAt": "2027-01-10T02:03:12Z",
  "exitCode": 0,
  "records": 250
}
```

- `POST` é **idempotente** por `runId`: repetir devolve `200` sem efeitos; a primeira vez devolve `201`.
- `task`: `^[a-z0-9][a-z0-9-]{0,63}$`. `records >= 0` ou ausente. `finishedAt >= startedAt`.
- Conflitos de concorrência (`RowVersion`) repetem a operação, no máximo 3 vezes.

## 8. Agente

- Configuração: `NILO_URL` e `NILO_API_KEY` (variáveis de ambiente). A chave nunca entra em argumentos nem em logs.
- Executa o comando diretamente, sem *shell*.
- Reencaminha stdin, stdout, stderr e sinais, sem guardar o output em memória.
- Lê a contagem da última linha `NILO_RECORDS=<n>` do stdout. Linhas muito longas não podem rebentar o leitor.
- Envia o resultado com timeout de 5 s e 3 tentativas com *backoff*.
- **Regra de ouro:** o Nilo nunca estraga a tarefa. O agente termina sempre com o exit code do comando, mesmo que a API esteja em baixo (aviso em stderr).
- Se o comando não arrancar, reporta e termina com `127`.
- Nunca envia o output do comando para a API.

## 9. Painel

Duas páginas Razor, sem framework JavaScript:

1. Lista de tarefas: estado (texto e cor), última execução, registos.
2. Detalhe: regras e histórico paginado.

Acesso com a mesma chave, através de cookie `HttpOnly`, `Secure` e `SameSite=Strict`. *Antiforgery* ativo. Fora de `localhost`, exige HTTPS.

## 10. Padrões de qualidade

- `Nullable` ativo, `TreatWarningsAsErrors`, analisadores .NET e `dotnet format`.
- `gofmt`, `go vet` e `golangci-lint` sem avisos.
- Cada regra existe **num único sítio**. Endpoints e páginas chamam os mesmos casos de uso.
- Sem repositórios genéricos sobre o EF Core, sem MediatR, sem AutoMapper. Uma interface só quando há uma necessidade real.
- Assíncrono com `CancellationToken` em todo o I/O. Consultas de leitura com `AsNoTracking` e projeções. Sem consultas N+1.
- Comentários explicam o porquê, não o quê.
- Sem segredos no repositório. `.env.example` só com valores fictícios.
- Não otimizar sem medir.

### Testes obrigatórios

- **Domain:** todas as regras, a sua precedência, as transições e os limites do prazo.
- **Integração (SQL Server real):** idempotência, autenticação, validação, monitor, outbox e concorrência.
- **Agente:** exit code preservado, leitura de `NILO_RECORDS`, API indisponível, comando inexistente.

## 11. Fluxo Git

Regras sem exceção:

1. `main` recebe apenas o commit inicial. Todo o resto vai para `feat/v0.1.0`.
2. **Cada alteração lógica = um commit + push imediato.** Conventional Commits.
3. Abrir um **PR em draft** logo após o primeiro commit da branch.
4. Antes de cada commit, compilar e correr os testes afetados. Nunca fazer push de código partido.
5. Sem `--force` e sem reescrever histórico.
6. **Um único merge, no fim**, com *merge commit* (sem squash), depois de o CI estar verde e de o Guilherme aprovar explicitamente.

### Arranque

Requer `gh auth login`. Se o repositório `kill74/nilo` já existir, parar e perguntar.

```bash
gh repo create kill74/nilo --public --clone \
  --description "Catch scheduled jobs that fail, go missing or silently import nothing."
cd nilo
git symbolic-ref HEAD refs/heads/main
# criar README.md (mínimo), LICENSE e .gitignore
git add README.md LICENSE .gitignore
git commit -m "chore: initialize repository"
git push -u origin main

git switch -c feat/v0.1.0
# primeiro commit da branch, depois:
git push -u origin feat/v0.1.0
gh pr create --draft --base main --title "feat: Nilo v0.1.0" \
  --body "Implements NILO.md. Progress is tracked in the checklist below."
gh repo edit --add-topic monitoring --add-topic cron --add-topic dotnet \
  --add-topic golang --add-topic sql-server
```

## 12. Plano de commits

Manter esta lista como checklist no corpo do PR. Dividir um passo em mais commits se ficar grande. Os testes entram no mesmo commit que o código.

- [ ] `docs: add specification` (copiar este ficheiro para `docs/`)
- [ ] `chore: scaffold solution, Go module and shared build settings`
- [ ] `ci: add build, lint and test workflow`
- [ ] `feat(domain): add task evaluation rules`
- [ ] `feat(db): add EF Core model and initial migration`
- [ ] `feat(api): add authenticated idempotent run ingestion`
- [ ] `feat(api): add task configuration and history endpoints`
- [ ] `feat(monitor): detect missing runs`
- [ ] `feat(alerts): deliver webhook alerts from outbox`
- [ ] `feat(agent): wrap commands and report results`
- [ ] `feat(web): add dashboard pages`
- [ ] `build: add Dockerfile and docker compose`
- [ ] `docs: complete README, API and contributor guides`

## 13. Apresentação do repositório

O `README.md` tem, por esta ordem: nome e frase de uma linha, badges (CI e licença), o problema, demonstração do comando, *quickstart* de menos de 5 minutos, diagrama, regras de alerta, configuração, limitações conhecidas e licença.

- Só afirmar o que está implementado e testado.
- Capturas de ecrã reais, nunca simuladas.
- `SECURITY.md`, `CONTRIBUTING.md`, templates e Dependabot incluídos.

## 14. Definição de concluído

- [ ] Num clone limpo, `docker compose up` arranca tudo seguindo apenas o README.
- [ ] Demonstrados: sucesso, falha, zero registos, execução em falta e recuperação.
- [ ] Parar a API não altera o resultado da tarefa vigiada.
- [ ] CI verde, sem avisos.
- [ ] PR revisto e checklist completa.
- [ ] Após aprovação: `gh pr ready && gh pr merge --merge --delete-branch`, seguido da tag `v0.1.0`.
