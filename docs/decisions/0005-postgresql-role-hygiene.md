# 0005: PostgreSQL role hygiene

Date: 2026-10-12. Implements the workspace rule on PostgreSQL privilege hygiene (`Projects/CLAUDE.md`).

## Decision

- **No temporary objects through PUBLIC.** The `PostgresRoleHygiene` migration runs
  `REVOKE TEMPORARY ON DATABASE <current database> FROM PUBLIC`.
  - It is a migration, not only `db/init`, for three reasons:
    - the database owner (`wma_migrator`) may issue it;
    - it reaches every existing database at its next deployment;
    - database ACLs are not copied from `template1`, so every new database, each test database included, needs it
      too.
  - The app never uses temporary tables. `Down` restores PUBLIC's default grant.
- **The app role carries its own timeouts.** `ALTER ROLE wma_app SET lock_timeout = '10s'` and
  `SET statement_timeout = '30s'`, the values the app already sets on its connections (`PersistenceSetup`).
  - On the role, they also bound any other connection as `wma_app`, such as psql or a tool.
  - `ALTER ROLE` needs a superuser, or `CREATEROLE` with admin on the role, which the migrator deliberately lacks.
    So it lives in `db/init/01-roles.sh`, which runs as the superuser on a fresh volume.
  - Clusters created before this need a one-time command (`docs/runbooks/migrations.md`). The development stack's
    cluster got it on 2026-10-12.
  - Operator commands that need longer (`notifications replay`, `seed --perf`) already raise the limit with
    `SET LOCAL statement_timeout`.
- **SECURITY DEFINER functions pin `search_path = pg_catalog, pg_temp`**, with fully qualified names and explicit
  casts inside. No other schema may be on the path: a schema a caller can create in would let best-match resolution
  pick the caller's function or operator over pg_catalog's.
  - There are none today. A test fails if one appears without exactly that path.
  - Its negative control creates three functions: one unpinned, one with its own schema on the path, and one
    pinned. Only the first two are reported.
- **Restores re-apply the revoke.** A dump does not carry database privileges, and a restored database never re-runs
  the migration. So `db/init` revokes TEMPORARY right after `CREATE DATABASE`, and `deploy/restore.sh` revokes it
  again after `pg_restore`, then asserts that `wma_app` has no TEMP privilege. The runbook's in-place restore has
  the same step (release review).

## Tests (`Schema/RoleHygieneTests`)

- `has_database_privilege('wma_app', current_database(), 'TEMPORARY')` is false, and `CREATE TEMP TABLE` as the
  app role fails with 42501.
- `pg_db_role_setting` holds `lock_timeout=10s` and `statement_timeout=30s` for `wma_app`, compared with the
  `PersistenceSetup` constants.
- The SECURITY DEFINER pin rule, with its negative control.
- Before the change, the TEMPORARY and timeout tests failed and the controls passed.
