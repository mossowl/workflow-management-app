---
title: Playwright text assertions flake when the same text is also announced in the polite live region
date: 2026-10-12
category: test-failures
module: browser tests
problem_type: test_failure
component: frontend
symptoms:
  - "members.spec.ts failed intermittently with a strict mode violation: getByText resolved to 2 elements"
  - "The same spec passed on rerun with no code change"
root_cause: test_isolation
resolution_type: test_fix
severity: medium
retire_when: "The SPA stops mirroring visible notices into a shared live region, or every spec scopes locators to a landmark by convention (for example a shared helper); check frontend/src/components/StatusRegion.tsx and Notice.tsx."
tags: [playwright, strict-mode, aria-live, live-region, flaky-test, locator, accessibility]
---

# Playwright text assertions flake when the same text is also announced in the polite live region

## Problem

The SPA announces status changes through one app-wide polite live region (`frontend/src/components/StatusRegion.tsx`, R20). A visible notice such as "You no longer have access to Acme." is also passed to `announce` (`frontend/src/components/Notice.tsx`), so for a moment the same text exists twice in the DOM: in the visible notice inside `<main>`, and in the visually hidden `role="status"` element outside it. A page-wide `page.getByText(...)` assertion then sometimes matches two elements, and Playwright's strict mode fails the test.

## Symptoms

- The M2 members spec failed now and then with a strict-mode violation: the text locator resolved to two elements.
- Reruns passed. Whether the second match exists depends on timing: the region clears its message and sets the new one about 50 ms later (`StatusRegion.tsx`, so a repeated message is announced again), so the duplicate appears only during part of the assertion's retry window.

## What Didn't Work

- **Rerunning or raising timeouts.** A longer timeout makes it more likely, not less, that the retry loop sees the live-region copy.
- **`{ exact: true }` alone.** It does not help when the announced message is exactly the visible text, as notices are.

## Solution

Scope text assertions to the page's main landmark, which contains everything the user sees and excludes the live region (fixed in the M2 review commit for `tests/e2e/specs/members.spec.ts` and `session.spec.ts`):

```ts
// Before: also matches the hidden role="status" copy
await expect(page.getByText("You no longer have access to Acme.")).toBeVisible();

// After
await expect(page.getByRole("main").getByText("You no longer have access to Acme.")).toBeVisible();
```

To assert the announcement itself, target the region on purpose: `page.getByRole("status")`.

## Why This Works

Playwright locators match hidden elements too. Visibility is checked only after the locator resolves, and strict mode requires exactly one match. The live region sits outside `<main>` (it is rendered by the provider, after the app's routes), so a locator chained from `getByRole("main")` can only find the visible copy. Because the duplicate is intermittent, an unscoped locator passes most runs, which is what makes this a flake rather than a plain failure.

## Prevention

- In U10, U11 and U14 specs, chain every visible-text assertion from `page.getByRole("main")` (or a narrower landmark or dialog). This matters more as the ticket journey and notifications start announcing comments, saves, conflicts and read-state changes.
- Keep the live region outside `<main>`. Moving it inside would quietly bring the duplicate back for scoped locators.
- When a text assertion is flaky with a "resolved to 2 elements" message, check whether the text was also passed to `announce`.

## Related Issues

- `docs/evidence/m2.md`: the browser runs (3 consecutive green runs after the fix).
- `docs/solutions/test-failures/chromium-hsts-preload-breaks-compose-host-app.md`: the other browser-test pitfall in this repo (how specs reach the app).
