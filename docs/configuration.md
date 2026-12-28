# Configuration

## Server

The server is configured by environment variables (see `.env.example`).

| Variable | Required | Description |
| --- | --- | --- |
| `NILO_API_KEY` | Yes | Shared secret. Agents present it as a Bearer token; the dashboard login uses the same key. Without it the API fails closed (every request `401`) and dashboard login cannot succeed. |
| `ConnectionStrings__Default` | Yes (Compose provides it) | SQL Server connection string. EF Core migrations run automatically at startup. |
| `Nilo__WebhookUrl` | No | Generic webhook receiving alert POSTs. Empty disables delivery; alerts stay in the outbox. |
| `ASPNETCORE_URLS` | No | Listen addresses. The Docker image sets `http://+:8080`. |

Under Docker Compose the variable is `NILO_WEBHOOK_URL` in `.env`, mapped to
`Nilo__WebhookUrl` for the container. `MSSQL_SA_PASSWORD` and
`NILO_HTTP_PORT` exist only for Compose.

Outside `localhost` the dashboard requires HTTPS: plain HTTP requests with a
non-loopback `Host` are redirected to HTTPS. Put a TLS-terminating proxy in
front for public deployments.

## Agent

| Variable | Required | Description |
| --- | --- | --- |
| `NILO_URL` | Yes, to report | Base URL of the server, e.g. `http://127.0.0.1:8080`. |
| `NILO_API_KEY` | Yes, to report | Same key as the server. It is only sent in the `Authorization` header — never as a command-line argument and never logged. |

If either variable is missing the agent prints a warning to stderr and still
runs the command, exiting with the command's exit code.

## Task rules

Rules are set per task with `PUT /api/v1/tasks/{name}`; see the
[API reference](api.md#put-apiv1tasksname). Tasks created implicitly by
their first run use these defaults:

| Rule | Default |
| --- | --- |
| `intervalMinutes` | `null` (missing detection off) |
| `graceMinutes` | `0` |
| `zeroTolerance` | `null` (rule off) |
| `minRatio` | `null` (rule off) |
| `warnExitCodes` | `[]` |
