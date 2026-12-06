---
title: A refetch that returns equal data keeps object identity, so effects keyed on query data never rerun
date: 2026-10-12
category: ui-bugs
module: frontend ticket detail
problem_type: ui_bug
component: frontend
symptoms:
  - "After the ticket detail refreshed, new comments did not appear at the end of a fully paged timeline"
  - "An effect keyed on the query's data does not rerun after a refetch that left that data unchanged"
root_cause: async_timing
resolution_type: code_fix
severity: medium
retire_when: "The timeline moves to useInfiniteQuery (whose refetch re-reads every loaded page), or structural sharing is turned off for the detail query; check frontend/src/routes/tickets/TicketDetail.tsx."
tags: [tanstack-query, react-query, structural-sharing, dataupdatedat, useeffect, pagination, timeline]
---

# A refetch that returns equal data keeps object identity, so effects keyed on query data never rerun

## Problem

The ticket detail query returns the ticket plus the first timeline page (50 entries, ascending). Further pages are loaded locally with "Show more activity" and kept in component state. The timeline is ascending, so new comments and events land after the last loaded page. The first M3 version never re-read loaded pages, so once a timeline was fully paged, new entries never appeared (fixed in the M3 review). The obvious fix, an effect keyed on the detail data or on `firstPage`, does not work. Once the timeline runs past one page the first page no longer changes, and TanStack Query's structural sharing then returns the same object references after a refetch. The effect's dependencies compare equal and it never reruns.

## Symptoms

- On a fully paged timeline, a comment posted by another user did not appear at the end after the detail refreshed, although the refresh succeeded.

## What Didn't Work

- **Depending on `detail.data` or on `firstPage`** (the reasoning behind the M3 review fix). Structural sharing is on by default and replaces only the parts of the result that changed, so an unchanged first page keeps its identity across refetches.

## Solution

Key the re-read on the time of the fetch, not on the data (`frontend/src/routes/tickets/TicketDetail.tsx`):

- `TicketDetail` passes `detail.dataUpdatedAt` down as `refreshedAt`.
- The `Timeline` effect depends on `[refreshedAt, timelineUrl]`, re-requests the last loaded page by its stored cursor, and replaces only that page, if it is still the tail.
- Entries are deduplicated by ID when the pages are joined, so overlap between the first page and a re-read page cannot double an entry.

## Why This Works

`dataUpdatedAt` changes on every successful fetch even when structural sharing preserves the data's identity, so it is a reliable "a refresh happened" signal. Only the tail page can gain entries in an ascending timeline (earlier pages are full and their cursors are stable), so re-reading that one page is enough.

## Prevention

- When an effect must react to "the query refetched", depend on `dataUpdatedAt`, not on the data object.
- For any ascending, locally paged list (the U14 notification list is descending and cursor-paged, so new items arrive on page one instead), decide explicitly which page can grow and re-read it on refresh.
- The dependency on `refreshedAt` looks redundant to a cleanup pass. Keep it, or replace the local paging with `useInfiniteQuery`, which re-fetches every loaded page on refetch.

## Related Issues

- Plan KTD11 (timeline cursor) and U10 in `docs/plans/2026-10-11-2149-feat-workflow-management-app-plan.md`.
- `docs/solutions/ui-bugs/tanstack-removequeries-before-navigate-refetches.md`: another TanStack Query caching behavior in this frontend.
