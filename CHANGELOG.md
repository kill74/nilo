# Changelog

All notable changes to Nilo are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions
follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

## [0.2.0] - 2026-12-29

### Added

- Production deployment: `docker-compose.prod.yml` (internal-only SQL
  network, least-privilege `nilo_migrator`/`nilo_app` logins via `db-init`,
  one-shot `--migrate` service, loopback-bound web port, resource limits,
  log rotation, healthchecks, optional bundled Caddy proxy) and the
  production deployment/backup/restore runbook in `docs/deployment.md`.
- `GET /api/v1/alerts` for pending and dead-letter (retry-exhausted) alerts,
  and authenticated Prometheus-style `GET /api/v1/metrics` gauges.
  `/health` now also reports `pendingAlerts`, `deadAlerts`, and
  `webhookConfigured`.
- Opt-in daily retention sweep (`Nilo__RetentionEnabled`,
  `Nilo__RunRetentionDays`, `Nilo__AlertRetentionDays`; off by default).
  Unsent alerts are never deleted.
- Agent: optional durable local spool (`NILO_SPOOL_DIR`) replaying
  undelivered reports on the next run, and a `nilo version` subcommand
  stamped at release time.
- Release workflow publishing multi-arch GHCR container images (with SBOM
  and provenance) and agent binaries with checksums on version tags.
- SCSS-based dashboard styles compiled to `wwwroot/css/site.css`, with the
  `Sass compile` CI job verifying that the compiled CSS is up to date.
- Updated GitHub Actions versions in the CI and Pages workflows
  (`checkout@v6`, `setup-dotnet@v6`, `setup-go@v7`, `setup-python@v7`,
  `golangci-lint-action@v9`).

### Changed

- Documentation screenshots recaptured from the current dashboard UI.

### Fixed

- Skip link is now only visible when it receives keyboard focus.
- Dark-mode link, muted-text, and focus-outline colors now meet contrast
  requirements on dark surfaces.
- Task rules list stacks to a single column on narrow screens.
- Login is rate-limited per IP (5/min, `429` with `Retry-After`), baseline
  security headers (CSP, `nosniff`, frame denial, referrer and permissions
  policies) are sent on every response, login outcomes and task saves are
  audit-logged, and webhook delivery no longer follows redirects.
- The server fails fast when `ConnectionStrings__Default` is missing
  instead of falling back to a built-in development credential, and proxy
  deployments no longer redirect-loop when `Nilo__TrustedProxyIp` is set.

## [0.1.0] - 2026-12-28

### Added

- v0.1.0: authenticated idempotent run ingestion (`POST /api/v1/runs`),
  task configuration and history endpoints, evaluation rules for failing,
  zero-record, low-record, and missing jobs, transactional outbox alerts
  delivered to a generic webhook with exponential-backoff retries, the Go
  `nilo` wrapping agent, Razor Pages dashboard, Docker Compose deployment,
  and the documentation website.
