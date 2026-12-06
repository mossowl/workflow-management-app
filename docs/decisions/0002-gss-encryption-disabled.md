# 0002 — GSS encryption disabled for database connections

Date: 2026-10-11. Raised in the M1 review.

## Context

Npgsql 10 negotiates GSSAPI encryption by default (`GSS Encryption Mode=Prefer`). To probe for it, it loads
`libgssapi_krb5.so.2`. Neither the `runtime` image (`aspnet:10.0.12-noble`) nor the `migrator` image
(`runtime-deps:10.0.12-noble`) ships Kerberos libraries, so every new physical connection logged
`Cannot load library libgssapi_krb5.so.2` before falling back to a plain connection. The connection still
worked, but the error line is noise in exactly the logs operators read during an incident.

Nothing in this deployment uses Kerberos: PostgreSQL runs as a compose service on a private network and
authenticates with passwords from `.env`.

## Decision

Disable GSS encryption, in one place per process kind:

- **Application and its CLI commands:** `PersistenceSetup.AddWorkflowPersistence` sets
  `GssEncryptionMode = Disable` through `NpgsqlConnectionStringBuilder`, so every connection string the app
  is given (compose, deploy, tests) gets it without repeating it.
- **Migrations bundle:** the EF bundle builds its connection from `--connection` and never calls
  `AddWorkflowPersistence`, so the `migrate` service sets the libpq-compatible `PGGSSENCMODE=disable`
  environment variable, which Npgsql honors. Observed: without it the bundle logs the libgssapi error twice;
  with it, zero times.

Compose connection strings no longer carry the setting.

## Consequences

If a future deployment needs Kerberos/GSSAPI, it must install the Kerberos libraries in the images and remove
both settings. Installing the libraries instead of disabling GSS was rejected: it adds packages to two images
for a feature nothing uses.
