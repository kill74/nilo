# Contributing

Thanks for considering a contribution. Nilo v0.1.0 is intentionally small:
one server, one agent, one webhook. Please keep changes inside that scope
(see the "Known limitations" section of the README) unless a change is
discussing a future milestone first.

## Development setup

Prerequisites: .NET SDK 10, Go (current stable), and Docker.

```bash
dotnet build
dotnet test        # needs Docker for the SQL Server integration tests
cd agent && go vet ./... && go test ./...
```

Agent lint in CI uses `golangci-lint` with `agent/.golangci.yml`. Run
`dotnet format` before committing; builds treat warnings as errors.

## How to contribute

1. Open an issue first for anything beyond a small fix, so scope and design
   are agreed before code is written.
2. Branch from `main`, use Conventional Commit messages in English, and put
   tests in the same change as the code they cover.
3. Keep every rule in one place: evaluation logic lives in `Nilo.Domain`,
   endpoints and pages share services in `Nilo.Web`. Avoid generic
   repositories, MediatR/AutoMapper, and interfaces without a real need.
4. Open a pull request against `main` with a green CI build
   (`dotnet format --verify-no-changes`, build, tests, Go vet/lint/test).
   Describe what changed and paste command output for behavior changes
   (curl responses, screenshots of the dashboard).
5. Never commit secrets: `.env` stays local, `.env.example` holds
   fictitious values only.

## Reporting bugs

Use the bug report template. Include the Nilo version/commit, how the
server and agent are deployed, the exact commands you ran, and the expected
vs. actual status transitions — redacting the API key and webhook URL.
