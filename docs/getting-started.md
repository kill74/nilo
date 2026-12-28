# Getting started

## Prerequisites

- Docker with the Compose plugin (for the server and SQL Server).
- Go (current stable) to build the agent, **or** any HTTP client to call
  `POST /api/v1/runs` directly as shown below.

## 1. Start the server

```bash
cp .env.example .env
# Edit .env: set NILO_API_KEY and MSSQL_SA_PASSWORD to real secrets.
docker compose up --build -d
curl http://127.0.0.1:8080/health
# {"status":"Healthy","database":"Healthy"}
```

The web service applies EF Core migrations on startup and publishes the
dashboard and API on port `8080` (override with `NILO_HTTP_PORT`).

## 2. Build the agent

```bash
cd agent
go build -o nilo ./cmd/nilo
```

## 3. Wrap your first command

```bash
export NILO_URL=http://127.0.0.1:8080
export NILO_API_KEY=<the key from your .env>
./nilo run --task import-customers -- python3 your-import.py
```

The agent forwards stdin/stdout/stderr unchanged and exits with your
command's exit code — even if the API is unreachable. To report how many
records the job processed, print one marker line to stdout:

```bash
./nilo run --task import-customers -- sh -c 'echo processing; echo NILO_RECORDS=250'
```

The last `NILO_RECORDS=<n>` line of stdout is sent with the run; command
output itself is never sent to the API.

## 4. See the result

Open <http://127.0.0.1:8080>, log in with the same API key, and you will see
the `import-customers` task with its status, last run, and record count.
Task rules (expected interval, grace period, zero tolerance, minimum record
ratio, warning exit codes) are configured with
`PUT /api/v1/tasks/{name}` — see the [API reference](api.md).

## No agent handy?

You can report a run directly:

```bash
curl -X POST http://127.0.0.1:8080/api/v1/runs \
  -H "Authorization: Bearer $NILO_API_KEY" \
  -H "Content-Type: application/json" \
  -d '{
    "runId": "4f0c2a9e-6b1d-4c57-9a3e-2d7f1b8c5e10",
    "task": "import-customers",
    "startedAt": "2027-01-10T02:00:00Z",
    "finishedAt": "2027-01-10T02:03:12Z",
    "exitCode": 0,
    "records": 250
  }'
```

Repeating the same `runId` is safe: the first POST returns `201`, repeats
return `200` without side effects.
