# Changelog

All notable changes to Nilo are documented here. The format follows
[Keep a Changelog](https://keepachangelog.com/en/1.1.0/), and versions
follow [Semantic Versioning](https://semver.org/spec/v2.0.0.html).

## [Unreleased]

### Added

- v0.1.0: authenticated idempotent run ingestion (`POST /api/v1/runs`),
  task configuration and history endpoints, evaluation rules for failing,
  zero-record, low-record, and missing jobs, transactional outbox alerts
  delivered to a generic webhook with exponential-backoff retries, the Go
  `nilo` wrapping agent, Razor Pages dashboard, Docker Compose deployment,
  and the documentation website.
