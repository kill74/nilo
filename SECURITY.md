# Security policy

## Reporting a vulnerability

Please report suspected vulnerabilities privately through GitHub's private
vulnerability reporting on this repository (Security tab → "Report a
vulnerability"), rather than opening a public issue. Include affected
versions and reproduction steps. If private reporting is unavailable to
you, contact the maintainer through their GitHub profile.

You will receive an acknowledgement, and fixes will be released before any
public disclosure wherever possible.

## Operational guidance

- Treat `NILO_API_KEY` as a production secret: generate a long random value,
  deliver it only through environment variables, and rotate it if leaked.
  It grants both run ingestion and dashboard access.
- Serve the dashboard over HTTPS when it is reachable beyond `localhost`
  (the server redirects non-loopback HTTP to HTTPS; terminate TLS in front
  of it for real deployments and set `Nilo__TrustedProxyIp` to the proxy's
  address so forwarded headers are honored from that one hop only — see
  `docs/deployment.md`).
- The webhook URL can itself be a secret-bearing endpoint; keep it in
  configuration, never in code or tickets.
- Command output is never sent to the API by the agent, but run metadata
  (task names, timestamps, exit codes, record counts) is stored in SQL
  Server — protect that database accordingly.
