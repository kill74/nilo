# Nilo

Catch scheduled jobs that fail, go missing or silently import nothing.

![CI](https://github.com/kill74/nilo/actions/workflows/ci.yml/badge.svg)
[![License: MIT](https://img.shields.io/badge/license-MIT-blue.svg)](LICENSE)

![Dashboard](docs/assets/screenshots/dashboard.png)

## Contents

- [The problem](#the-problem)
- [Demonstration](#demonstration)
- [Quickstart](#quickstart-under-5-minutes)
- [How it works](#how-it-works)
- [Alert rules](#alert-rules)
- [Configuration](#configuration)
- [Known limitations](#known-limitations)
- [Documentation](#documentation)
- [Security](#security)
- [Contributing](#contributing)
- [License](#license)

## The problem

Scheduled jobs fail in three quiet ways: they exit non-zero and nobody
notices, they stop running entirely, or they "succeed" while importing zero
rows. Cron e-mail and exit codes alone miss the second and third cases.
Nilo wraps a command, reports its exit code and how many records it
processed, evaluates every run against simple rules, and sends one webhook
alert when a task's status changes.

## Demonstration

```bash
nilo run --task import-customers -- python import.py
```

The agent forwards the command's stdin/stdout/stderr unchanged, exits with
the command's exit code, and reports the outcome to the API. Print one
`NILO_RECORDS=<n>` line to stdout to also report how many records the job
processed. Command output itself is never sent to the API.

## Quickstart (under 5 minutes)

```bash
cp .env.example .env
# Set NILO_API_KEY and MSSQL_SA_PASSWORD in .env, then:
docker compose up --build -d
curl http://127.0.0.1:8080/health   # {"status":"Healthy","database":"Healthy"}

cd agent && go build -o nilo ./cmd/nilo && cd ..
export NILO_URL=http://127.0.0.1:8080
export NILO_API_KEY=<the key from your .env>
./agent/nilo run --task import-customers -- sh -c 'echo NILO_RECORDS=250'
```

Open <http://127.0.0.1:8080> and log in with the same key to see the task.
Full walkthrough: [docs/getting-started.md](docs/getting-started.md).

## How it works

```mermaid
flowchart LR
    C[Supervised command] -->|stdout and exit code| A[nilo agent - Go]
    A -->|POST /api/v1/runs| W[Nilo.Web]
    W --> D[(SQL Server)]
    M[Missing monitor] --> D
    O[Alert dispatcher] --> D
    O -->|webhook| H[Teams / Slack / other]
    U[Browser] --> W
```

Details: [docs/architecture.md](docs/architecture.md).

## Alert rules

The first matching rule wins for every run:

| Condition | Status |
| --- | --- |
| Exit code is in the task's warning codes | `Warning` |
| Exit code is not 0 | `Failing` |
| Zero records beyond the tolerated streak | `Failing` |
| Records below `minRatio` × median of recent healthy runs | `Warning` |
| Anything else | `Healthy` |

Separately, a monitor running every 60 seconds marks a task `Missing` when
it passes `interval + grace` since its last completion. Alerts fire only on
status change (including recovery to `Healthy`) and are delivered to one
configured webhook with exponential-backoff retries (five attempts max).

## Configuration

Server and agent are configured by environment variables
(`NILO_API_KEY`, `ConnectionStrings__Default`, `Nilo__WebhookUrl` /
`NILO_URL`, …) and per-task rules via `PUT /api/v1/tasks/{name}`.
See [docs/configuration.md](docs/configuration.md) and
[docs/api.md](docs/api.md).

## Known limitations

- **Single instance only.** Run one web process; the monitor and dispatcher
  loops assume no leader election.
- **One shared API key.** No users, roles, or multi-tenancy in v0.1.0.
- **One generic webhook.** Teams/Slack-specific formatting is up to the
  receiving endpoint.
- **No scheduling and no log collection.** Nilo observes jobs you already
  run; it does not run them for you, retry them, or store their output.
- **SQL Server only** (EF Core migrations target SQL Server).
- Record counting requires the job to print the `NILO_RECORDS=<n>` marker.

## Documentation

- [Getting started](docs/getting-started.md)
- [Architecture](docs/architecture.md)
- [API reference](docs/api.md)
- [Configuration](docs/configuration.md)
- [Production deployment](docs/deployment.md)
- [Development](docs/development.md)
- [Website](https://kill74.github.io/nilo/) (published from `docs/`)

## Security

See [SECURITY.md](SECURITY.md) for how to report vulnerabilities and the
operational security guidance.

## Contributing

See [CONTRIBUTING.md](CONTRIBUTING.md) for the development setup, test
requirements, and the pull-request process.

## License

[MIT](LICENSE)
