# Migrations

Migrations ship as an EF Core migrations bundle in the `workflow-management-app-migrator` image and run as the
one-shot `migrate` service before the app starts (KTD14). The bundle connects as `wma_migrator`, which owns the
schema. The app connects as `wma_app`, which can read and write rows but cannot change the schema (tested in
`Schema/MigrationTests`).

## Checks

- `dotnet ef migrations has-pending-model-changes` fails the pipeline if the model and the migrations disagree
  (`scripts/ci.sh`, step migration-checks).
- `Migrations/PriorSchemaTests` takes a database down to `M2Baseline`, which also runs every later migration's
  `Down`. It fills the database the way an M2 deployment held it, migrates to head, and requires every ticket,
  comment, activity event, membership and organization row to be unchanged field for field.

## Migrations and reversibility

| Migration | Change | Reversible |
|---|---|---|
| InitialSchema | All tables, keys and constraints. | Yes, but `Down` drops every table and so all data. **Destructive.** |
| RevokeAppWritesOnMigrationsHistory | Revokes the app role's writes on the history table. | Yes. |
| UserSessionExpiryIndexes | Session expiry indexes. | Yes. |
| M2Baseline | None (marks the M2 schema). | Yes (no-op). |
| TicketListIndexes | Keyset list indexes. | Yes; `Down` restores the previous index. |
| NotificationIndexes | Claim, list and unread-count indexes. | Yes. |
| PostgresRoleHygiene | Revokes TEMPORARY on the database from PUBLIC (decision 0005). | Yes; `Down` grants it back. |

Every migration after `InitialSchema` only adds or replaces indexes, or changes grants.

## One-time command for clusters created before 2026-10-12

`db/init/01-roles.sh` now gives the app role its own lock and statement timeouts. It runs only on a fresh database
volume, so a cluster created earlier needs this once, as the superuser (decision 0005):

```sh
docker compose exec db psql -U postgres -d postgres -v ON_ERROR_STOP=1 \
  -c "ALTER ROLE wma_app SET lock_timeout = '10s'" -c "ALTER ROLE wma_app SET statement_timeout = '30s'"
```

For a deployment, use `docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env exec db …`. It takes
effect for new connections; restart the app afterwards. None rewrites or drops
data.

## Supported application and schema combinations

- **Application N with schema N** is the only supported combination: `migrate` always runs before the app starts.
- **Application N-1 with schema N**: expected to work across every migration so far, because none of them removes
  or renames a column the older application reads. This is by inspection of the migrations, not tested. Use it only
  for the minutes of an upgrade, not as a steady state.
- **Application N with schema N-1** (migration not run) is unsupported. The app may rely on indexes or grants the
  migration adds.

## Rolling back

Prefer restoring the pre-upgrade backup (`backup-restore.md`) over running `Down` migrations. To step back
schema-only:

```sh
docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env run --rm migrate \
  --connection "Host=db;Port=5432;Database=workflow;Username=wma_migrator;Password=<migrator password>" <TargetMigration>
```

Never target `0` or anything before `InitialSchema` on a database with data.
