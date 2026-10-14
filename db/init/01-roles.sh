#!/bin/bash
# Creates the migrator role (owns the schema) and the DML-only app role (KTD14), then the
# application database. Default privileges are set in template1 as well, so databases the
# integration tests create (KTD16) grant the app role the same access as the real one.
set -euo pipefail

psql -v ON_ERROR_STOP=1 --username "$POSTGRES_USER" --dbname postgres \
  -v migrator_pw="$MIGRATOR_DB_PASSWORD" -v app_pw="$APP_DB_PASSWORD" <<'SQL'
CREATE ROLE wma_migrator LOGIN CREATEDB PASSWORD :'migrator_pw';
CREATE ROLE wma_app LOGIN PASSWORD :'app_pw';
\connect template1
ALTER DEFAULT PRIVILEGES FOR ROLE wma_migrator IN SCHEMA public
  GRANT SELECT, INSERT, UPDATE, DELETE ON TABLES TO wma_app;
ALTER DEFAULT PRIVILEGES FOR ROLE wma_migrator IN SCHEMA public
  GRANT USAGE, SELECT ON SEQUENCES TO wma_app;
\connect postgres
CREATE DATABASE workflow OWNER wma_migrator;
SQL
