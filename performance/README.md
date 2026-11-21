# Performance measurement

The target (plan Success Criteria): p95 API latency of 300 ms or less for the ticket list and detail, on 10,000
tickets with 20 concurrent sessions. The run reports the target as met or not met from its own figures.

## Run

Stop the other JH stacks first, so the caps below are the only JH load on the host:

```sh
WMA_TAG=<version>-<sha> performance/run.sh        # 3 repetitions; e.g. WMA_TAG=0.1.0-<sha> from scripts/ci.sh
```

`performance/run.sh`:

1. Deploys the versioned image as its own project, `jh-wma-perf`, on a fresh volume, with `X-Query-Count` on
   (`Diagnostics:QueryCount`, perf runs only).
2. Runs `seed --perf 10000`: the demo accounts plus 10,000 tickets split evenly between Acme and Globex.
   - Statuses are 15% open, 25% in progress and 60% resolved; three quarters of the tickets are assigned.
   - Every fifth ticket has three comments, each with its activity events.
   - The data is a pure function of the ticket number, so every run gets the same rows. It is written in one
     transaction with a 10-minute statement timeout.
3. Runs `performance/k6/list-detail.js` once per repetition. It also samples the notification queue age (the oldest
   pending work row) every 2 s.
4. Measures time to usable content with Playwright (`tests/e2e/specs/time-to-usable.spec.ts`), 10 samples at
   1280 px and 10 at 375 px.
5. Removes the project (`PERF_KEEP=1` keeps it).

## Workload

- 20 sessions (k6 virtual users) spread over the five demo users. Each repeats this iteration: list (first page,
  25 rows), list page 2 (by cursor), list filtered by status, then the detail of a ticket from the first page,
  followed by a 1 s pause. The pause makes them 20 sessions rather than 20 tight loops.
- During the measurement, one comment per second from Ada keeps notification work flowing for the queue-age sample. Each
  commenting session fetches the open tickets once and reuses them, so no unmeasured list requests add load.
- 1 minute of warm-up (not reported), then 5 minutes measured; 3 repetitions.
- Everything goes through the TLS proxy, as a real client would. k6 skips verification of the local CA.

## Output

`performance/results/<UTC run id>/`:

| File | Content |
|---|---|
| `environment.txt` | Image, commit, build mode, host CPU and memory, container caps, k6 version, dataset counts, request mix, warm-up, duration, repetitions, cache state. |
| `run.log` | The run's progress and the per-repetition summaries. |
| `rep<n>/summary.json` | k6's full summary: per-endpoint latency percentiles and failure rates (measurement phase), and query counts. |
| `rep<n>/k6.log` | k6's output, ending with the per-endpoint table. |
| `rep<n>/raw.csv.gz` | Every sample k6 recorded (about 3 MB per repetition, committed); the results file records each sha256. |
| `rep<n>/queue-age.csv` | Pending work rows and the oldest one's age, every 2 s. |
| `time-to-usable-<project>.json` | Time-to-usable samples in ms. |

Failed and timed-out requests count in the latency figures (k6 records every request). A repetition where 1% or more
of any endpoint's measured requests failed fails k6's threshold, and the run stops: such figures are failures, not
latencies (see `performance/results/20261012T060006Z-INVALID/INVALID.md`). Each virtual user keeps its cookies across
iterations (`noCookiesReset`), so it stays one signed-in session. The results write-up is
`docs/results/performance-<date>.md`.
