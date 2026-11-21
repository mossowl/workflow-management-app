# Recorded demo

The demo is a Playwright recording of the browser journey (`tests/e2e/specs/journey.spec.ts`, the first test). The
recording stops on failure, so a finished recording means the journey passed.

1. Ada signs in and creates "Printer jammed".
2. She assigns it to Ben and comments.
3. Ben signs in in his own browser, opens the ticket, starts progress and resolves it.
4. Ada reloads. The status, assignee and the five timeline entries persist.

| File | Who | Bytes | sha256 |
|---|---|---|---|
| [`demo/journey-ada.webm`](demo/journey-ada.webm) | Ada's browser | 735243 | `0e97ddd080c45866c7934b19b5b9142c8debaa412e0b04b7be45ee0cc029a9be` |
| [`demo/journey-ben.webm`](demo/journey-ben.webm) | Ben's browser | 248805 | `7e5ba4387289b25f34778edd7cc783e675bc3e78c74ea9dbb2fbf44de9b6b2b6` |

## How it was recorded

- 2026-10-12, in the browser-test stack (`app-e2e`), built from commit `d2fa759`. The image ID is
  `sha256:a9c75cdc…`, the same as `workflow-management-app:0.1.0-d2fa7593ec0b`.
- At 1280×800, with `slowMo` of 400 ms per action so it can be followed. Command:
  `docker compose --profile e2e run --rm e2e npx playwright test --config playwright.demo.config.ts`.
- `journey.spec.ts` opens each user's browser context through `newContext()`, which turns on recording when
  `DEMO_VIDEO_DIR` is set. Contexts made by hand are outside Playwright's `video` option.
- The file names come from the order and length of the two recordings: Ada's context is open for the whole
  journey, Ben's only for his part.

## Not shown here

- **The notification step** (Ben reading his assignment notification) is covered by `notifications.spec.ts` and
  by the smoke test. The smoke test runs on a fresh deployment of the versioned image, from sign-in through
  resolution and reading the notification (`docs/evidence/m5/deploy/03-smoke.log`).
- **The deployment itself** is not where the demo was recorded. The journey resets the database through the test
  endpoint, which a deployment never maps.
