# Changelog

All notable changes to Nilo are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions
follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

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

## [0.1.0] - 2026-12-28

### Added

- v0.1.0: authenticated idempotent run ingestion (`POST /api/v1/runs`),
  task configuration and history endpoints, evaluation rules for failing,
  zero-record, low-record, and missing jobs, transactional outbox alerts
  delivered to a generic webhook with exponential-backoff retries, the Go
  `nilo` wrapping agent, Razor Pages dashboard, Docker Compose deployment,
  and the documentation website.
