# Backup and restore

## Back up

```sh
deploy/backup.sh                 # default project jh-wma-deploy
```

It writes `backups/<project>-<UTC time>.dump`, a `pg_dump -Fc` of the `workflow` database. It also writes a
`.counts` file beside it holding the ticket, comment, activity, notification and user counts (no data). Both files
are owner-only. `backups/` is git-ignored, because a dump holds password hashes, session tickets and Data Protection
keys. **Never commit a dump or attach it to evidence.** Record only what the script prints: path, size and sha256.

## Restore into a separate, clean environment

```sh
WMA_TAG=<version>-<sha> deploy/restore.sh backups/<dump> [project=jh-wma-restore] [port=8444]
```

The script:

1. Removes and recreates the restore project from nothing (its own network and volume; never `jh-wma-deploy`).
2. Starts its database (the init script creates the `wma_migrator` and `wma_app` roles) and runs `pg_restore`,
   which stops at the first error.
3. Revokes TEMPORARY on the database from PUBLIC again and checks that `wma_app` has no TEMP privilege. Database
   privileges are not part of a dump, and the migration that revokes them already ran in the source (decision 0005).
4. Compares the restored counts with the backup's `.counts` file before anything starts, and fails on any
   difference.
5. Runs `migrate`, which has nothing to apply for a dump from the same version, and starts the app and proxy.
6. Runs `deploy/smoke.sh` against the restored environment.

The restore project is left running for inspection. Remove it with
`docker compose -p jh-wma-restore -f deploy/compose.deploy.yaml --env-file deploy/.env down -v`.

Because the Data Protection keys are restored with the data, sessions issued before the backup stay valid in the
restored environment until they expire (R26).

## Restore over the deployment itself

Prove it first in a separate project, as above. Then:

1. Stop the app: `docker compose -f deploy/compose.deploy.yaml --env-file deploy/.env stop app proxy`.
2. Recreate the database volume: `down -v`, then `up -d --wait db`.
3. Run `pg_restore -U postgres -d workflow --exit-on-error` from the dump.
4. Revoke TEMPORARY again and check it:
   - `psql -U postgres -d workflow -c "REVOKE TEMPORARY ON DATABASE workflow FROM PUBLIC"`;
   - `SELECT has_database_privilege('wma_app', 'workflow', 'TEMP')` must return `f`.
5. Start everything: `up -d --wait`.
