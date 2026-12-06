# This run is invalid

Run `20261012T060006Z`, kept as a record of the failure. **Do not read latencies from it.**

- **What happened:** k6 empties each virtual user's cookie jar at the start of every iteration unless
  `noCookiesReset` is set. Each session signed in once, then sent every later request without its session cookie.
- **Effect:** 14,383 requests to the ticket endpoints answered 401, and 162 answered 200. In the measurement phase,
  5,883 of 5,903 list requests and 5,883 of 5,903 filtered-list requests failed (99.7%), each in about a
  millisecond. Page 2 and detail ran only 20 times, from each session's first iteration.
- **Fix:** `performance/k6/list-detail.js` sets `noCookiesReset: true`. A threshold now fails any repetition where
  1% or more of an endpoint's measured requests fail, so a run like this one cannot pass.
- **Still usable:**
  - the environment and caps record;
  - the time-to-usable samples, taken with Playwright after k6 on an otherwise idle stack;
  - the footprint snapshots;
  - the 6 s `seed --perf 10000` timing.
