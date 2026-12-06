# Demo accounts

The demo bootstrap (R3) is the only source of accounts and memberships: there is no sign-up or invitation
flow. Apply it after migrating:

```sh
docker compose up -d --wait app
docker compose run --rm app seed
```

`seed` is idempotent. It uses fixed IDs and adds only rows that are missing, so running it again changes
nothing (existing users keep their password hashes and security stamps).

## Accounts

All five accounts share the demo password **`Demo-pass-1`**. It is a documented demo value, not a secret;
Identity stores only its hash.

| User name | Display name | User ID |
|---|---|---|
| `ada` | Ada | `0199a000-0000-7000-8000-000000000101` |
| `ben` | Ben | `0199a000-0000-7000-8000-000000000102` |
| `cy` | Cy | `0199a000-0000-7000-8000-000000000103` |
| `gus` | Gus | `0199a000-0000-7000-8000-000000000104` |
| `hana` | Hana | `0199a000-0000-7000-8000-000000000105` |

## Organizations and memberships

| Organization | Organization ID | Administrator | Members |
|---|---|---|---|
| Acme | `0199a000-0000-7000-8000-000000000001` | Ada | Ben, Cy |
| Globex | `0199a000-0000-7000-8000-000000000002` | Gus | Hana, Cy |

Cy belongs to both organizations, so organization selection and isolation are testable with one account.

## Expected counts after seeding a clean database

| Table | Rows |
|---|---|
| `organizations` | 2 |
| `users` | 5 |
| `memberships` | 6 (2 administrators) |
| `tickets`, `comments`, `activity_events`, `notifications`, `notification_work`, `idempotency_records` | 0 |

Browser tests reset to exactly this state with `POST /api/test/reset`, which exists only when
`Testing:ResetEndpoint` is true.
