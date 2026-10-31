---
title: Removing an organization's cached queries before navigating away makes still-mounted screens refetch it
date: 2026-10-12
category: ui-bugs
module: frontend
problem_type: ui_bug
component: frontend
symptoms:
  - "After an administrator removes themselves, the members screen refetches the organization they just left"
  - "The refetch 404s and can start the access-loss flow in parallel with the planned navigation"
root_cause: async_timing
resolution_type: code_fix
severity: medium
retire_when: "The client no longer clears an organization's cache from a screen that still observes it; check every removeQueries call under frontend/src for its position relative to navigate."
tags: [tanstack-query, react-query, removequeries, navigation, race, react-router, cache]
---

# Removing an organization's cached queries before navigating away makes still-mounted screens refetch it

## Problem

When a user leaves an organization (self-removal on the members screen), the client must drop that organization's cached data (KTD15: query keys start with `["org", orgId]`). Calling `queryClient.removeQueries` while the members screen is still mounted removes the cache entries out from under live `useQuery` observers. On their next render they see no data and fetch again. The request goes to an organization the user no longer belongs to, gets the non-disclosing 404, and the API client's org-404 event starts the access-loss flow, racing the navigation the success handler is about to perform.

## Symptoms

- The self-removal path re-requested the left organization's members right after the removal succeeded (found in the M2 review).
- Depending on timing, the user could see the access-loss handling ("You no longer have access to …") instead of, or alongside, the intended "You left …" notice.

## What Didn't Work

- **Clearing the cache first so the next screen cannot see stale data.** The goal is right but the order is wrong: clearing first is what triggers the refetch.

## Solution

Order the steps so nothing on screen observes the queries when they are removed (`frontend/src/routes/Members.tsx`, the self-removal `onSuccess`):

1. `await queryClient.fetchQuery({ ...organizationsQuery, staleTime: 0 })`: re-read the organization list, so the picker does not route back in from a stale cached list.
2. `await navigate("/", { replace: true, state: { notice } })`: unmount the organization's screens.
3. `queryClient.removeQueries({ queryKey: ["org", org.id] })`: drop the data once no observer holds it.

## Why This Works

`removeQueries` deletes cache entries but does not unmount components. A mounted observer that loses its query gets a fresh, empty query from the cache on its next render, and with no data it fetches. Navigating first unmounts those observers, so removal then has nothing to wake up. Refreshing the organization list before navigating keeps the destination route from acting on a list that still contains the left organization.

## Prevention

- Treat "navigate, then `removeQueries`" as the rule whenever the queries being removed belong to the screen performing the removal.
- The access-loss handler in `frontend/src/routes/AppLayout.tsx` still calls `removeQueries` before `navigate`. The M2 review fix reordered only the self-removal path. Apply the same order there when that handler is next touched, or confirm that a refetch from it cannot change what the user sees.
- `frontend/src/routes/Members.test.tsx` checks that self-removal re-reads the organization list and shows "You left Acme.". It does not yet assert that no request reaches the left organization after the removal. Adding that assertion would catch a reordering regression directly.

## Related Issues

- Plan KTD15 (organization-keyed query cache) and U6 (access loss) in `docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md`.
