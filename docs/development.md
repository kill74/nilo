# Development

## Prerequisites

- .NET SDK 10 (`global.json` pins the feature band).
- Go current stable.
- Docker (integration tests run a real SQL Server via Testcontainers).
- Optional: `golangci-lint` for the agent lint pass that CI runs.

## Build and test

```bash
# .NET
dotnet build
dotnet test                 # Domain unit tests + integration tests (needs Docker)

# Agent
cd agent
go vet ./...
go test ./...
golangci-lint run ./...
```

`dotnet build` treats warnings as errors and runs the recommended .NET
analyzers; `dotnet format --verify-no-changes` must be clean. Integration
tests in `tests/Nilo.IntegrationTests` boot the real web host against a
throwaway SQL Server container — no local database needed.

## Layout

```text
src/Nilo.Domain/          pure rules, no dependencies
src/Nilo.Infrastructure/  EF Core, migrations, webhook sender
src/Nilo.Web/             APIs, dashboard, background services
agent/                    Go agent (cmd/nilo, internal/runner, internal/report)
tests/                    xUnit domain and integration suites
docs/                     this documentation (source of the website)
```

Dependency direction is `Web -> Infrastructure -> Domain`. Each evaluation
rule lives in exactly one place (`Nilo.Domain`); endpoints and pages share
the same services (`RunIngestionService`, `TaskService`).

## Conventions

- Code, commits, docs, and UI text are in English. Commits follow
  Conventional Commits.
- Async I/O takes a `CancellationToken` everywhere; timestamps come from
  `TimeProvider`, never `DateTime.Now`.
- Read queries use `AsNoTracking` with projections; no generic repositories,
  no MediatR/AutoMapper. Add an interface only for a real need.
- Tests land in the same commit as the code they cover.
- Never commit secrets. `.env.example` holds fictitious values only.

See [CONTRIBUTING.md](https://github.com/kill74/nilo/blob/main/CONTRIBUTING.md) for the pull-request process.

## CI

`.github/workflows/ci.yml` runs the .NET restore, format check, build, and
tests; the Go vet, lint, and test pass; and the internal link check plus a
strict MkDocs build. Workflow actions are referenced by major version tag:
`actions/checkout@v6`, `actions/setup-dotnet@v6`, `actions/setup-go@v7`,
`actions/setup-python@v7`, and `golangci/golangci-lint-action@v9`. The
Pages workflow uses `actions/configure-pages@v5`,
`actions/upload-pages-artifact@v4`, and `actions/deploy-pages@v4`, the
versions recommended by the official GitHub Pages documentation.
