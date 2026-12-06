# Accessibility: keyboard and screen-reader checks

KTD17 asks for axe on every journey state, a scripted keyboard-only journey, and a written manual keyboard check.

## Automated (executed)

- `tests/accessibility/specs/axe.spec.ts` runs axe with the WCAG 2.1 AA tags (`wcag2a`, `wcag2aa`, `wcag21a`,
  `wcag21aa`) at 375×812 and 1280×800. It covers: sign-in, with and without an error; the organization picker; the
  ticket list, empty and filled; ticket detail; the create form with field errors; the conflict panel; the members
  screen, its removal confirmation, and the last-administrator error; the revoked-access notice; the duplicate-create
  (idempotency mismatch) notice; and the session-expired panel. Each state must have zero violations.
- `tests/accessibility/specs/keyboard.spec.ts` completes the journey at both widths using only Tab, typing, arrow
  keys and Enter: sign in, open New ticket, title, choose an assignee, create, open the ticket, start progress,
  comment, and resolve. At every stop it asserts that the focused control shows a visible focus outline.

Results are recorded in `docs/evidence/m3.md`. At commits `485a804` and `2b26722`, all 8 axe tests and the keyboard
journey passed in both projects, in two consecutive full runs each.

## Manual check (pending)

A person still needs to do a manual pass with a real keyboard and a screen reader (for example NVDA with Firefox, or
Orca with Chromium). The automated runs cannot judge whether announcements are sensible. Check list:

1. Sign in with the keyboard only. Errors are announced once.
2. In the organization switcher, arrow keys change the organization and the new name is visible in the header.
3. Ticket list: the filters are reachable, and changing one updates the URL and the list. "Next page" and
   "First page" are reachable.
4. Ticket detail: the status button names only the next step. The assignee select lists "Unassigned" and the current
   members. Saving unchanged values announces "No changes."
5. Conflict: the panel's heading takes focus, the explanation is read, and both actions are reachable.
6. Comment: "Comment added." is announced and the field clears.
7. Members: the removal confirmation takes focus and names the unassign effect. The last-administrator error is
   announced.
8. At 375px nothing scrolls horizontally, and an open ticket replaces the list until "Back to tickets".

Status: **pending (human)**. It needs a human tester and was not executed by the implementation agent.
