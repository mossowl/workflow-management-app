# Performance results, 2026-10-12

**The 300 ms p95 target is met** for list and detail, on 10,000 tickets with 20 concurrent sessions, within the
track's caps. In the reported run, the worst p95 over three repetitions was 13.2 ms for the list and 39.2 ms for
the detail, with no failed requests.

The figures below come from `performance/results/20261012T081123Z/summary.md`. `performance/summarize.mjs`
generates that file from the run's raw outputs, and CI checks it against them.

## Setup

| Item | Value |
|---|---|
| Image | `workflow-management-app:0.1.0-d2fa7593ec0b` (`sha256:a9c75cdc…`), Release build, production frontend |
| Host | Linux 6.8.0-138-generic, Intel Core i5-12400 (12 CPUs), 23.3 GiB RAM, Docker 29.1.3 |
| Caps as Docker applied them | app 1 CPU / 1 GiB, db 0.5 / 768 MiB, proxy 0.5 / 256 MiB, k6 1 / 1 GiB. MemorySwap equal to Memory for every container (no swap). |
| Track budget during the run | 3.00 CPUs, 3.00 GiB (4.00 GiB during time-to-usable) of the 3 CPU / 5 GiB budget. Checked twice per repetition by `scripts/check-compose.sh --running`: memory.events `max`, `oom` and `oom_kill` 0, no restarts, no OOM kills. |
| Dataset | `seed --perf 10000`: 10,000 tickets, 6,000 comments, 23,500 activity events. Fixed seed; seeding took 6 s. |
| Workload | k6 2.0.0, 20 sessions over the five demo users. Each iteration: list, list page 2, list filtered by status, detail, then a 1 s pause. Plus 1 comment/s. All through the TLS proxy. |
| Phases | 1 min warm-up (not reported), then 5 min measured; 3 repetitions; cache warm. |

## Results (measurement phase)

| Endpoint | p50 (ms, per rep) | p95 (ms, per rep) | Worst p95 | Requests | Failed | Queries per request |
|---|---|---|---|---|---|---|
| list | 4.4 / 3.4 / 4.3 | 13.2 / 11.0 / 12.0 | 13.2 | 17,392 | 0 | 3–4 |
| list page 2 | see summary.md | | 12.1 | 17,392 | 0 | 3 |
| list filtered | see summary.md | | 11.6 | 17,392 | 0 | 3 |
| detail | 3.9 / 3.2 / 3.6 | 39.2 / 14.6 / 16.4 | 39.2 | 17,392 | 0 | 5–6 |

- **Query counts** are flat. The list runs 3–4 commands whatever the page size. The occasional fourth is probably the session store's periodic `last_seen_at` update, but this run did not verify that.
  The detail runs 5–6 commands however long the timeline. The same holds in `Diagnostics/QueryCountTests`.
- **Notification queue age:** the oldest pending work row was at most 1.8 s old, with at most 2 pending, under 1
  comment/s. This is about one worker idle interval (2 s).
- **Time to usable content** (navigation to a list whose first row and both filters are ready; 10 samples per width):
  - median 314 ms at 1280 px (p90 377, max 684) and 274 ms at 375 px (p90 389, max 404);
  - the earlier valid run, `20261012T074536Z`, measured 127 and 114 ms;
  - in this run the footprint check ran in parallel with the samples, so the spread is a property of the shared host,
    not of the app.

## Runs

| Run | Status |
|---|---|
| `20261012T060006Z-INVALID` | **Invalid.** k6 reset each session's cookies every iteration, so 99.7% of list requests were 401s. Its low latencies are failures (`INVALID.md`). |
| `20261012T074536Z` | Valid, with the same verdict: worst p95 15.3 ms (list) and 39.9 ms (detail), 0 failed. Its footprint snapshots predate the memory.events check. |
| `20261012T081123Z` | Valid; the run reported above. |

## Limits of this measurement

- One machine; the load generator shares the host with the app, though each has its own cap.
- The workload is read-heavy with light writes. Contention between writers on one ticket is covered by the
  concurrency tests, not by this run.
- Time to usable is measured in a browser that already holds the app's assets after the first sample, which is how a
  signed-in user reaches the list.
