# Permission matrix

The server is the only authorization boundary. Organization, membership, and assignee IDs supplied by
a client confer no authority: every request resolves the caller's **current** membership in the target
organization from the authenticated identity (R6, KTD6).

| Action | Not signed in | Not a current member of the org | Member | Administrator |
|---|---|---|---|---|
| Sign in / sign out | sign in only | — | yes | yes |
| List own organizations | 401 | (org not listed) | yes | yes |
| List current members of the org (R31) | 401 | 404 | yes | yes |
| Remove a membership (R9, R30) | 401 | 404 | 403 | yes, unless it leaves zero administrators (409 `last_administrator`), self-removal included |
| List / filter tickets | 401 | 404 | yes | yes |
| View ticket and timeline | 401 | 404 | yes | yes |
| Create ticket | 401 | 404 | yes | yes |
| Edit title / description (any status, R33) | 401 | 404 | yes | yes |
| Assign / unassign to a current member (R31) | 401 | 404 | yes | yes |
| Progress status forward (R12) | 401 | 404 | yes | yes |
| Comment (any status, R33) | 401 | 404 | yes | yes |
| List / mark own notifications in the org (R29) | 401 | 404 | yes, own only | yes, own only |
| Replay failed notification work (R24) | — | — | — | — (operator CLI inside the app container only) |

Notes:

- "404" is the non-disclosing response (R7): it is identical whether the organization or resource exists
  elsewhere or not at all. 403 is only returned to a current member whose role is insufficient.
- Membership creation, role changes, invitations, and sign-up do not exist; accounts come from the demo
  bootstrap (`seed/README.md`).
- A removed member keeps nothing: their next request to that organization is 404 (R10), their tickets
  are unassigned in the removal transaction (R30), and their pending notification work is skipped (R23).
  Their past comments and activity remain, labeled "former member".
