# Nilo

Catch scheduled jobs that fail, go missing or silently import nothing.

Nilo watches automatic tasks — scripts, imports, synchronizations — and
alerts you when one fails, does not run within its deadline, or finishes
"successfully" while processing zero records, or far fewer than usual.

```bash
nilo run --task import-customers -- python import.py
```

## How it works

1. The `nilo` agent wraps your command, forwards its output, and reports the
   exit code plus an optional record count to the API.
2. The server evaluates every run against the task rules and stores the new
   state together with an outbox alert in a single transaction.
3. A background monitor marks overdue tasks as `Missing`.
4. Alerts are delivered as POSTs to one generic webhook URL you configure
   (Teams, Slack, or any HTTP endpoint that accepts JSON).

![Dashboard listing monitored tasks in different states](assets/screenshots/dashboard.png)

![Task details with rules and run history](assets/screenshots/task-details.png)

## Start here

- [Getting started](getting-started.md) — run the full stack with Docker
  Compose in under five minutes and send your first supervised run.
- [Architecture](architecture.md) — components, data model, and rules.
- [API reference](api.md) — ingestion, task configuration, and history.
- [Configuration](configuration.md) — environment variables and task rules.
- [Development](development.md) — commands, layout, conventions, and CI.

## Status

Nilo v0.1.0 targets a single server instance with a single shared API key.
There is no scheduling, multi-tenancy, user management, or log collection —
see [known limitations](https://github.com/kill74/nilo/blob/main/README.md#known-limitations) in the README.
