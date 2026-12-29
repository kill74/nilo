# API reference

Base URL examples use `http://127.0.0.1:8080`. All `/api/v1` endpoints
require the shared key:

```http
Authorization: Bearer <NILO_API_KEY>
```

The comparison is constant-time. Errors are returned as
`application/problem+json` (RFC 9457 problem details).

| Method and path | Description |
| --- | --- |
| `POST /api/v1/runs` | Record a run. Creates the task if it does not exist. |
| `GET /api/v1/tasks` | List tasks with status and last-run summary. |
| `PUT /api/v1/tasks/{name}` | Create or configure a task's rules. |
| `GET /api/v1/tasks/{name}/runs` | Paginated run history (newest first, page size capped at 100). |
| `GET /api/v1/alerts` | Undelivered alerts (`state=dead` default, or `state=pending`). |
| `GET /api/v1/metrics` | Prometheus-style gauges for alert/task counts. |
| `GET /health` | Application and database status. No authentication. |

## `POST /api/v1/runs`

```json
{
  "runId": "4f0c2a9e-6b1d-4c57-9a3e-2d7f1b8c5e10",
  "task": "import-customers",
  "startedAt": "2027-01-10T02:00:00Z",
  "finishedAt": "2027-01-10T02:03:12Z",
  "exitCode": 0,
  "records": 250
}
```

Validation:

- `task` must match `^[a-z0-9][a-z0-9-]{0,63}$`.
- `runId` must be a non-empty UUID.
- `finishedAt` must not be earlier than `startedAt`.
- `records` is optional; when present it must be `>= 0`.

Responses:

- First delivery of a `runId`: `201` with
  `{ "runId": ..., "task": ..., "status": "<new status>" }`.
- Repeat delivery of the same `runId`: `200` with the same body shape and
  the task's current status. Nothing is re-evaluated or re-alerted.
- Invalid payload: `400` problem details.
- Missing or wrong key: `401` problem details.

A task created implicitly by its first run starts with no rules
(`intervalMinutes: null`, `graceMinutes: 0`, zero/ratio rules off, no
warning exit codes, status evaluated from that first run).

## `GET /api/v1/tasks`

Returns every task ordered by name:

```json
[
  {
    "id": "23be3728-2474-4a55-b8e5-76fcb50f1c8c",
    "name": "import-customers",
    "status": "Healthy",
    "intervalMinutes": null,
    "graceMinutes": 0,
    "zeroTolerance": null,
    "minRatio": null,
    "warnExitCodes": [],
    "createdAt": "2027-01-10T02:00:00Z",
    "lastCompletedAt": "2027-01-10T02:03:12Z",
    "zeroStreak": 0,
    "lastRunFinishedAt": "2027-01-10T02:03:12Z",
    "lastRunExitCode": 0,
    "lastRunRecords": 250
  }
]
```

`status` is one of `Pending`, `Healthy`, `Warning`, `Failing`, `Missing`.
The `lastRun*` fields describe the newest stored run and are `null` before
the first run.

## `PUT /api/v1/tasks/{name}`

Creates the task (`201`) or replaces its rules (`200`). Status and counters
are not reset by an update.

```json
{
  "intervalMinutes": 1440,
  "graceMinutes": 60,
  "zeroTolerance": 2,
  "minRatio": 0.5,
  "warnExitCodes": [2]
}
```

| Field | Meaning | Validation |
| --- | --- | --- |
| `intervalMinutes` | Expected period between completions; `null` disables `Missing` detection. | `> 0` when set |
| `graceMinutes` | Extra time past the interval before a task is `Missing`. | `>= 0` |
| `zeroTolerance` | Consecutive zero-record runs accepted before `Failing`; `null` disables. | `>= 0` when set |
| `minRatio` | Warn when records fall below this ratio of the recent healthy median; `null` disables. | `>= 0` when set |
| `warnExitCodes` | Exit codes that produce `Warning` instead of `Failing`; duplicates are removed. | any integers |

Returns the full task object (same shape as the list entries).

## `GET /api/v1/tasks/{name}/runs`

Query parameters: `page` (default 1) and `pageSize` (default 50, clamped to
100). Returns:

```json
{
  "task": "import-customers",
  "page": 1,
  "pageSize": 2,
  "totalCount": 3,
  "items": [
    { "runId": "...", "startedAt": "...", "finishedAt": "...", "exitCode": 0, "records": 250 }
  ]
}
```

Runs are ordered by `finishedAt` descending. Unknown tasks return `404`
problem details.

## `GET /health`

No authentication. Returns `200` with
`{ "status": "Healthy", "database": "Healthy", "pendingAlerts": 0, "deadAlerts": 0, "webhookConfigured": true }`
when the database is reachable, otherwise `503` with `status` and
`database` set to `Unhealthy`. The alert counts are informational only and
never change the Healthy verdict.

## Alerts and metrics

`GET /api/v1/alerts` lists undelivered outbox alerts, newest first.
`state=dead` (the default) returns alerts that exhausted all five delivery
attempts; `state=pending` returns alerts still awaiting delivery. Query
parameters `page` (default 1) and `pageSize` (default 50, clamped to 100)
work as for run history. Any other `state` value returns `400`.

```json
{
  "state": "dead",
  "page": 1,
  "pageSize": 50,
  "totalCount": 1,
  "items": [
    {
      "id": "7d3a1f2e-0000-4000-8000-000000000001",
      "taskId": "23be3728-2474-4a55-b8e5-76fcb50f1c8c",
      "taskName": "import-customers",
      "fromStatus": "Healthy",
      "toStatus": "Failing",
      "reason": "Exit code 1.",
      "createdAt": "2027-01-10T02:03:12Z",
      "sentAt": null,
      "attempts": 5,
      "nextAttemptAt": "2027-01-10T02:15:00Z"
    }
  ]
}
```

`GET /api/v1/metrics` returns Prometheus-style gauges as
`text/plain; version=0.0.4`: `nilo_alerts_pending`, `nilo_alerts_dead`,
`nilo_tasks_total`, and `nilo_webhook_configured` (1/0). Both endpoints
require the Bearer key like every `/api/v1` route.

## Webhook payloads

When `Nilo__WebhookUrl` is configured, each alert is POSTed as JSON:

```json
{
  "alertId": "7d3a1f2e-0000-4000-8000-000000000001",
  "task": "import-customers",
  "fromStatus": "Healthy",
  "toStatus": "Failing",
  "reason": "Exit code 1.",
  "at": "2027-01-10T02:03:12Z"
}
```

Delivery uses a 5-second timeout. Failed deliveries retry up to five
attempts with exponential backoff (1, 2, 4, 8 minutes between attempts);
only `2xx` responses count as delivered. Building a Teams- or
Slack-specific format is out of scope for v0.1.0 — adapt at the receiving
endpoint.
