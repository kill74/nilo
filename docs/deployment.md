# Production deployment

This guide covers running Nilo in production with `docker-compose.prod.yml`:
a single web instance behind a TLS-terminating proxy, SQL Server on an
internal-only network, least-privilege database logins, and a one-shot
migration step. For a five-minute local trial, use
[Getting started](getting-started.md) instead.

> **Single instance only.** Run exactly one `web` process. The missing-task
> monitor and alert dispatcher assume there is no leader election, so a
> second replica can double-process transitions. Do not scale `web` out
> until that changes.

## Topology

```text
Internet ──HTTPS──▶ proxy (Caddy, 172.30.0.2) ──HTTP──▶ web ──SQL──▶ sqlserver
                                                              (backend net,
                                                         internal only)
```

Agents report to the public HTTPS URL (`NILO_URL`). The web port is also
bound to loopback on the host (`127.0.0.1:${NILO_HTTP_PORT:-8080}`) for
local tunnels and incident access; it is never published on a LAN interface.

## Prerequisites

- Docker with the Compose plugin on the host.
- A DNS name pointing at the host (required for the bundled proxy).
- OpenSSL for secret generation.

## 1. Configure secrets

```bash
cp .env.example .env
chmod 600 .env
openssl rand -hex 32        # NILO_API_KEY
openssl rand -hex 16        # each database password (x3, all distinct)
```

Set every placeholder in `.env`. The three database passwords must be
distinct 32-character mixed-alphanumeric values:

| Variable | Used by |
| --- | --- |
| `MSSQL_SA_PASSWORD` | SQL Server `sa` only (break-glass administration) |
| `NILO_DB_MIGRATOR_PASSWORD` | `nilo_migrator` login (owns the schema, runs migrations) |
| `NILO_DB_APP_PASSWORD` | `nilo_app` login (runtime DML only) |

Set `NILO_DOMAIN`/`NILO_ALLOWED_HOST` to your public hostname. Confirm no
placeholder survived:

```bash
grep -Eq 'change-me|Your_strong_password1' .env && echo "replace placeholders first"
```

## 2. First installation

```bash
# 1. Start only SQL Server and wait for it to become healthy.
docker compose -f docker-compose.prod.yml up -d sqlserver

# 2. Create the Nilo database and the migrator/app logins (idempotent).
docker compose -f docker-compose.prod.yml --profile init run --rm db-init

# 3. Apply EF migrations as nilo_migrator.
docker compose -f docker-compose.prod.yml --profile migrate run --rm migrate

# 4. Start the web service (builds locally, or set NILO_WEB_IMAGE to a
#    published ghcr.io/kill74/nilo-web:<version>@sha256:<digest>).
docker compose -f docker-compose.prod.yml up -d web

# 5. Optional: start the bundled TLS proxy (needs NILO_DOMAIN).
docker compose -f docker-compose.prod.yml --profile proxy up -d proxy
```

Verify:

```bash
curl http://127.0.0.1:8080/health
# {"status":"Healthy","database":"Healthy","pendingAlerts":0, ...}
curl https://<your-domain>/health
```

Then log in at `https://<your-domain>/` with `NILO_API_KEY`.

The proxy profile uses the bundled Caddy (`deploy/Caddyfile`) at the fixed
frontend IP `172.30.0.2`. The web service honors
`X-Forwarded-For`/`X-Forwarded-Proto` **only** from `Nilo__TrustedProxyIp`
(compose sets it to `172.30.0.2`, one hop limit). Without that trust, a
TLS-terminating proxy deployment redirect-loops between HTTP and HTTPS.
If you bring your own proxy instead, set `NILO_TRUSTED_PROXY_IP` to that
proxy's address as seen by the web container, have the proxy set the
forwarded headers, and never trust all sources.

> **SQL Server certificate:** until SQL Server presents a certificate from
> your own CA, the production compose file sets
> `NILO_SQL_TRUST_CERT=true`, which encrypts the web-to-SQL connection but
> does not authenticate the server. SQL Server stays on the internal-only
> backend network with no published port. To authenticate properly: issue
> a certificate with SAN `DNS:sqlserver` from a private CA, mount it into
> SQL Server (`mssql-conf network.tlscert`/`network.tlskey`), install the
> CA certificate into the web image's trust store at build time, and set
> `NILO_SQL_TRUST_CERT=false`. Treat the interim setting as a known
> residual risk, not a completed control.

## 3. Agents in production

Download the agent binary for your platform from the GitHub Release, verify
it against `checksums.txt` (`sha256sum -c checksums.txt`), and confirm with
`nilo version`. Agents must use the HTTPS URL beyond localhost:

```bash
export NILO_URL=https://<your-domain>
export NILO_API_KEY=<the shared key>
```

For hosts where losing a report during an outage is unacceptable, enable
the durable spool with an absolute path on persistent storage:

```bash
export NILO_SPOOL_DIR=/var/lib/nilo/spool
```

Undelivered reports are queued atomically and replayed (oldest first,
duplicates deduplicated server-side by `runId`) at the start of the next
supervised run. Permanent validation failures are kept as `.dead` files
beside the queue for inspection instead of blocking it.

## 4. Observability

- `GET /health` returns database status plus `pendingAlerts`, `deadAlerts`,
  and `webhookConfigured`. Counts never change the Healthy verdict;
  `deadAlerts > 0` means delivery exhausted its retries.
- `GET /api/v1/metrics` (authenticated) exposes Prometheus gauges
  `nilo_alerts_pending`, `nilo_alerts_dead`, `nilo_tasks_total`,
  `nilo_webhook_configured`. Alert on `nilo_alerts_dead > 0`.
- `GET /api/v1/alerts?state=dead` lists exhausted alerts with task names;
  `state=pending` lists awaiting delivery. See the
  [API reference](api.md#alerts-and-metrics).
- Logs record dashboard login success/failure and every task save, plus an
  error when an alert exhausts retries. Login attempts are rate-limited to
  5 per minute per IP (`429` with `Retry-After`).
- Watch container logs with rotation already configured in compose
  (`json-file`, 10m × 5 per service).

## 5. Retention

Retention is off by default. Enable it deliberately:

```bash
NILO_RETENTION_ENABLED=true
NILO_RUN_RETENTION_DAYS=90
NILO_ALERT_RETENTION_DAYS=90
```

A daily sweep deletes runs older than the run window and **sent** alerts
older than the alert window, in batches. Unsent alerts (pending and
dead-letter) are never deleted automatically. Keep the run window well
beyond what evaluation needs (the median rule uses recent history only).

## 6. Backup and restore

```bash
# Inside the SQL container (adjust names/password from .env):
sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b \
  -Q "BACKUP DATABASE [Nilo] TO DISK=N'/var/opt/mssql/data/Nilo-$(date +%F).bak' \
      WITH FORMAT,INIT,NAME=N'Nilo backup',CHECKSUM"
docker compose -f docker-compose.prod.yml cp \
  sqlserver:/var/opt/mssql/data/Nilo-$(date +%F).bak ./backups/
# Verify the backup file exists and copy it off-host.
```

Restore into a database on a healthy server (get logical file names first
with `RESTORE FILELISTONLY`):

```bash
sqlcmd -S localhost -U sa -P "$MSSQL_SA_PASSWORD" -C -b \
  -Q "RESTORE DATABASE [Nilo] FROM DISK=N'/var/opt/mssql/data/Nilo-YYYY-MM-DD.bak' \
      WITH FILE=1,REPLACE,RECOVERY, \
      MOVE N'Nilo' TO N'/var/opt/mssql/data/Nilo.mdf', \
      MOVE N'Nilo_log' TO N'/var/opt/mssql/data/Nilo_log.ldf', CHECKSUM"
```

Then start `web` against the restored database and confirm `/health` and
`/api/v1/tasks`. **Test this restore procedure before you depend on it.**

## 7. Upgrade and rollback

1. Take a backup (above).
2. Re-run `db-init` (idempotent; it also resets login passwords from `.env`,
   so keep `.env` passwords current).
3. Run the `migrate` profile with the new image, then start `web` with the
   new `NILO_WEB_IMAGE` digest.
4. Verify `/health`, dashboard login, and one supervised agent run.

Rollback: redeploy the previous image digest. If the new release applied
migrations, there is no automatic down-migration — restore the pre-upgrade
backup instead. Note that changing `MSSQL_SA_PASSWORD` in `.env` does not
change an already-initialized data volume's `sa` password; rotate it with
`ALTER LOGIN` through SQL Server when needed.

## Troubleshooting

| Symptom | Likely cause / fix |
| --- | --- |
| `/health` returns `503` | Database unreachable or migrations pending. Check `sqlserver` logs, then run the `migrate` profile as `nilo_migrator`. |
| `deadAlerts > 0` | Webhook delivery exhausted 5 attempts. Inspect `GET /api/v1/alerts?state=dead` and the webhook endpoint; fixing the endpoint does not resend old alerts automatically. |
| `webhookConfigured: false` | `NILO_WEBHOOK_URL` is empty; alerts accumulate as pending. |
| Login returns `429` | Rate limit (5/min/IP). Wait for `Retry-After` or check for credential guessing in logs. |
| HTTPS redirect loop behind your own proxy | Forwarded headers not trusted: set `NILO_TRUSTED_PROXY_IP` to the proxy's source IP as seen by the web container. |
| SQL certificate validation errors | `NILO_SQL_TRUST_CERT=false` without a CA-issued `DNS:sqlserver` certificate installed. See the certificate note above. |
| Migration permission errors | Migrations must run as `nilo_migrator` (db_owner), not `nilo_app`. Run the `migrate` profile. |
