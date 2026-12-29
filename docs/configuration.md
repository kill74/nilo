# Configuration

## Server

The server is configured by environment variables (see `.env.example`).

| Variable | Required | Description |
| --- | --- | --- |
| `NILO_API_KEY` | Yes | Shared secret. Agents present it as a Bearer token; the dashboard login uses the same key. Without it the API fails closed (every request `401`) and dashboard login cannot succeed. |
| `ConnectionStrings__Default` | Yes | SQL Server connection string. Required explicitly; startup fails fast when missing. Migrations run at startup unless `Nilo__AutoMigrateOnStartup=false`, in which case apply them with the one-shot `dotnet Nilo.Web.dll --migrate` mode (see [Deployment](deployment.md)). |
| `Nilo__WebhookUrl` | No | Generic webhook receiving alert POSTs. Empty disables delivery; alerts stay in the outbox. |
| `Nilo__AutoMigrateOnStartup` | No | `true` (default) migrates at startup. `false` for the least-privilege production flow where a separate migrator login runs `--migrate`. |
| `Nilo__TrustedProxyIp` | No | Single reverse-proxy IP whose `X-Forwarded-For`/`X-Forwarded-Proto` headers are honored (one hop). Empty disables forwarded-header processing. |
| `Nilo__RetentionEnabled` | No | Enables the daily retention sweep. Default `false`; nothing is deleted while disabled. |
| `Nilo__RunRetentionDays` | No | Delete runs finished more than this many days ago. Null/non-positive disables run retention. |
| `Nilo__AlertRetentionDays` | No | Delete *sent* alerts older than this many days. Unsent alerts are never deleted. Null/non-positive disables alert retention. |
| `AllowedHosts` | No | Comma/semicolon host allowlist (`AllowedHosts__0`, `__1`, … in Compose). Defaults to `*` in the shipped `appsettings.json`; production compose restricts it. |
| `ASPNETCORE_URLS` | No | Listen addresses. The Docker image sets `http://+:8080`. |

Under Docker Compose the variable is `NILO_WEBHOOK_URL` in `.env`, mapped to
`Nilo__WebhookUrl` for the container. `MSSQL_SA_PASSWORD` and
`NILO_HTTP_PORT` exist only for Compose.

Outside `localhost` the dashboard requires HTTPS: plain HTTP requests with a
non-loopback `Host` are redirected to HTTPS. Behind a TLS-terminating
proxy, set `Nilo__TrustedProxyIp` to the proxy's address (as seen by the
web container) so forwarded headers are honored from that one hop only —
without it the proxy deployment redirect-loops. See
[Deployment](deployment.md) for the full production topology.

## Agent

| Variable | Required | Description |
| --- | --- | --- |
| `NILO_URL` | Yes, to report | Base URL of the server, e.g. `http://127.0.0.1:8080`. |
| `NILO_API_KEY` | Yes, to report | Same key as the server. It is only sent in the `Authorization` header — never as a command-line argument and never logged. |
| `NILO_SPOOL_DIR` | No | Absolute path of a durable local spool. Unset/`off` (default) drops undeliverable reports after retries. When set, failed reports are queued atomically and replayed at the start of the next run; permanently invalid reports are kept as `.dead` files beside the queue. |

If either `NILO_URL`/`NILO_API_KEY` is missing the agent prints a warning to
stderr and still runs the command, exiting with the command's exit code
(with a spool configured, the report is queued instead of dropped).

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
