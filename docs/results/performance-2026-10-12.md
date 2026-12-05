# Performance results, 2026-10-12

**The 300 ms p95 target is met** for list and detail, on 10,000 tickets with 20 concurrent sessions, within the
track's caps. On the **release image `workflow-management-app:0.1.0-1868e2d52cd3`** (run `20261012T133228Z`), the
worst p95 over three repetitions was 20.9 ms for the list (24.2 ms filtered) and 48.7 ms for the detail, with no
failed requests.

The figures come from `performance/results/20261012T133228Z/summary.md`. `performance/summarize.mjs` generates that
file from the run's raw outputs, and CI checks it against them. The sections below describe the earlier run
`20261012T092744Z` on `adde98a`'s image. It had the same setup and the same verdict, and the release-state run
supersedes it.

## Release-state run (`20261012T133228Z`)

| Endpoint | Worst p95 (ms) | Failed | Queries per request |
|---|---|---|---|
| list | 20.9 | 0 | 3–4 |
| list page 2 | 17.1 | 0 | 3 |
| list filtered | 24.2 | 0 | 3 |
| detail | 48.7 | 0 | 5–6 |

- Queue age: at most 1.8 s.
- Time to usable: median 200 ms (1280 px) and 189 ms (375 px).
- Every footprint snapshot read 3.00 CPUs and 3.00–4.00 GiB, with swap equal to memory, memory.events clean, no
  restarts and no OOM kills.

## Setup

| Item | Value |
|---|---|
| Image | `workflow-management-app:0.1.0-adde98a5c787` (CI at `adde98a`), Release build, production frontend |
| Host | Linux 6.8.0-138-generic, Intel Core i5-12400 (12 CPUs), 23.3 GiB RAM, Docker 29.1.3 |
| Caps as Docker applied them | app 1 CPU / 1 GiB, db 0.5 / 768 MiB, proxy 0.5 / 256 MiB, k6 1 / 1 GiB. MemorySwap equal to Memory for every container (no swap). |
| Track budget during the run | 3.00 CPUs, 3.00 GiB (4.00 GiB during time-to-usable) of the 3 CPU / 5 GiB budget. Checked twice per repetition by `scripts/check-compose.sh --running`: memory.events `max`, `oom` and `oom_kill` 0, no restarts, no OOM kills. |
| Dataset | `seed --perf 10000`: 10,000 tickets, 6,000 comments, 23,500 activity events. Fixed seed; seeding took 6 s. |
| Workload | k6 2.0.0, 20 sessions over the five demo users. Each iteration: list, list page 2, list filtered by status, detail, then a 1 s pause. Plus 1 comment/s (each commenting session fetches its open tickets once). All through the TLS proxy. |
| Phases | 1 min warm-up (not reported), then 5 min measured; 3 repetitions; cache warm. |

## Results (measurement phase)

| Endpoint | p50 (ms, per rep) | p95 (ms, per rep) | Worst p95 | Requests | Failed | Queries per request |
|---|---|---|---|---|---|---|
| list | 6.2 / 6.2 / 3.1 | 12.3 / 13.6 / 11.2 | 13.6 | 17,433 | 0 | 3–4 |
| list page 2 | 5.5 / 5.4 / 2.5 | 11.8 / 12.4 / 10.5 | 12.4 | 17,433 | 0 | 3 |
| list filtered | 5.4 / 5.1 / 2.4 | 11.2 / 12.4 / 10.4 | 12.4 | 17,433 | 0 | 3 |
| detail | 6.4 / 6.0 / 3.0 | 21.7 / 31.0 / 13.2 | 31.0 | 17,433 | 0 | 5–6 |

- **Query counts** are flat. The list runs 3–4 commands whatever the page size. The occasional fourth is probably the session store's periodic `last_seen_at` update, but this run did not verify that.
  The detail runs 5–6 commands however long the timeline. The same holds in `Diagnostics/QueryCountTests`.
- **Notification queue age:** the oldest pending work row was at most 2.0 s old, with at most 2 pending, under 1
  comment/s. This is about one worker idle interval (2 s).
- **Time to usable content** (navigation to a list whose first row and both filters are ready; 10 samples per width):
  median 193 ms at 1280 px (p90 210, max 409) and 186 ms at 375 px (p90 206, max 206). Earlier valid runs measured
  127/114 ms and 314/274 ms; the spread follows the shared host, not the app.

## Runs

| Run | Status |
|---|---|
| `20261012T060006Z-INVALID` | **Invalid.** k6 reset each session's cookies every iteration, so 99.7% of list requests were 401s. Its low latencies are failures (`INVALID.md`). |
| `20261012T074536Z` | Valid, same verdict (worst p95 15.3 / 39.9 ms), on tag `d2fa759`. Superseded (same reason as the next row); its footprint snapshots predate the memory.events check. |
| `20261012T081123Z` | Valid, same verdict (worst p95 13.2 / 39.2 ms), on tag `d2fa759`. Superseded: the commenting sessions refetched their tickets per comment, about 300 unmeasured requests per repetition. |
| `20261012T092744Z` | Valid; detailed in this file (tag `0.1.0-adde98a5c787`). Superseded by the release-state run. |
| `20261012T133228Z` | Valid; the **release image** `0.1.0-1868e2d52cd3`; the reported verdict. |

## Limits of this measurement

- One machine; the load generator shares the host with the app, though each has its own cap.
- The workload is read-heavy with light writes. Contention between writers on one ticket is covered by the
  concurrency tests, not by this run.
- Time to usable is measured in a browser that already holds the app's assets after the first sample, which is how a
  signed-in user reaches the list.
