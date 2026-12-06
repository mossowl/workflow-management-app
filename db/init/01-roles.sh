#!/bin/bash
# Creates the migrator role (owns the schema) and the DML-only app role (KTD14), with the app role's lock and
# statement timeouts, then the application database. Default privileges are set in template1 as well, so databases
# the integration tests create (KTD16) grant the app role the same access as the real one. TEMPORARY is revoked from
# PUBLIC per database by the PostgresRoleHygiene migration (decision 0005). Runs only on a fresh volume; clusters
# created before these timeouts need the one-time command in docs/runbooks/migrations.md.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v migrator_pw="$MIGRATOR_DB_PASSWORD" -v app_pw="$APP_DB_PASSWORD" <<'SQL'
CREATE ROLE wma_migrator LOGIN CREATEDB PASSWORD :'migrator_pw';
CREATE ROLE wma_app LOGIN PASSWORD :'app_pw';
-- The app's own connection options set these too (PersistenceSetup); on the role they also bound any other
-- connection as wma_app (decision 0005). Must equal PersistenceSetup.DefaultLockTimeout/DefaultStatementTimeout.
ALTER ROLE wma_app SET lock_timeout = '10s';
ALTER ROLE wma_app SET statement_timeout = '30s';
\connect template1
ALTER DEFAULT PRIVILEGES FOR ROLE wma_migrator IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO wma_app;
ALTER DEFAULT PRIVILEGES FOR ROLE wma_migrator IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO wma_app;
\connect postgres
CREATE DATABASE workflow OWNER wma_migrator;
-- Also done by the PostgresRoleHygiene migration; here too because a database restored from a dump (pg_restore into
-- a fresh volume) never re-runs that migration, and database privileges are not part of the dump (decision 0005).
REVOKE TEMPORARY ON DATABASE workflow FROM PUBLIC;
SQL
