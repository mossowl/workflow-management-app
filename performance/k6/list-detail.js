// List and detail latency under 20 concurrent sessions (U17, KTD19). Run by performance/run.sh; see
// performance/README.md for the request mix and what is recorded.
import http from "k6/http";
import { check, sleep } from "k6";
import { Counter, Trend } from "k6/metrics";

const BASE = __ENV.BASE_URL;
const OUT = __ENV.OUT_DIR;
const PASSWORD = "Demo-pass-1"; // documented demo account (seed/README.md), not a secret
const WARMUP = __ENV.WARMUP ?? "1m";
const DURATION = __ENV.DURATION ?? "5m";
// Sessions are spread over the five demo users; each user sees only their organizations' tickets.
const USERS = ["ada", "ben", "cy", "gus", "hana"];
const STATUSES = ["open", "in_progress", "resolved"];

const queryCount = new Trend("query_count");
const commentsPosted = new Counter("comments_posted");

export const options = {
  insecureSkipTLSVerify: true, // the deployment's local CA; this run measures latency, not trust
  // Each virtual user is one signed-in session for the whole run. k6 otherwise empties the cookie jar at every
  // iteration, and every request after the first iteration fails with 401 (the first run did exactly that).
  noCookiesReset: true,
  discardResponseBodies: false,
  scenarios: {
    warmup: { executor: "constant-vus", vus: 20, duration: WARMUP, exec: "browse", tags: { phase: "warmup" } },
    measure: { executor: "constant-vus", vus: 20, duration: DURATION, startTime: WARMUP, exec: "browse", tags: { phase: "measure" } },
    // Comments keep notification work flowing during the measurement, so the queue age is sampled under load.
    comments: {
      executor: "constant-arrival-rate", rate: 1, timeUnit: "1s", duration: DURATION, startTime: WARMUP,
      preAllocatedVUs: 4, maxVUs: 8, exec: "comment", tags: { phase: "measure" },
    },
  },
  summaryTrendStats: ["count", "min", "med", "avg", "p(90)", "p(95)", "p(99)", "max"],
};

const session = { org: null, user: null };

function xsrf() {
  const jar = http.cookieJar().cookiesForURL(BASE);
  return jar["XSRF-TOKEN"] ? decodeURIComponent(jar["XSRF-TOKEN"][0]) : "";
}

function signIn(user) {
  http.get(`${BASE}/api/session/antiforgery`, { tags: { endpoint: "setup" } });
  const res = http.post(`${BASE}/api/session`, JSON.stringify({ userName: user, password: PASSWORD }), {
    headers: { "Content-Type": "application/json", "X-XSRF-TOKEN": xsrf() },
    tags: { endpoint: "setup" },
  });
  if (res.status !== 200) throw new Error(`sign-in as ${user} failed: ${res.status}`);
  http.get(`${BASE}/api/session/antiforgery`, { tags: { endpoint: "setup" } });
  const orgs = http.get(`${BASE}/api/organizations`, { tags: { endpoint: "setup" } }).json();
  session.user = user;
  session.org = orgs[(__VU + __ITER) % orgs.length].id;
}

function get(path, endpoint) {
  const res = http.get(`${BASE}${path}`, { tags: { endpoint } });
  check(res, { [`${endpoint} 200`]: (r) => r.status === 200 });
  const count = res.headers["X-Query-Count"];
  if (count !== undefined) queryCount.add(Number(count), { endpoint });
  return res;
}

export function browse() {
  if (!session.org) signIn(USERS[(__VU - 1) % USERS.length]);
  const base = `/api/organizations/${session.org}/tickets`;

  const first = get(base, "list");
  const page = first.status === 200 ? first.json() : { items: [], nextCursor: null };
  if (page.nextCursor) get(`${base}?cursor=${encodeURIComponent(page.nextCursor)}`, "list_page2");
  get(`${base}?status=${STATUSES[__ITER % STATUSES.length]}`, "list_filtered");
  if (page.items.length > 0) get(`${base}/${page.items[__ITER % page.items.length].id}`, "detail");

  sleep(1); // a reading pause between screens: 20 sessions, not 20 tight loops
}

export function comment() {
  if (!session.org) signIn("ada"); // Ada is in Acme only; her comments notify each ticket's assignee and creator
  const list = http.get(`${BASE}/api/organizations/${session.org}/tickets?status=open`, { tags: { endpoint: "comment_setup" } });
  const items = list.status === 200 ? list.json().items : [];
  if (items.length === 0) return;
  const ticket = items[__ITER % items.length];
  const res = http.post(
    `${BASE}/api/organizations/${session.org}/tickets/${ticket.id}/comments`,
    JSON.stringify({ body: `Perf comment ${__VU}-${__ITER}` }),
    {
      headers: { "Content-Type": "application/json", "X-XSRF-TOKEN": xsrf(), "Idempotency-Key": `perf${__VU}x${__ITER}x${Date.now()}` },
      tags: { endpoint: "comment" },
    },
  );
  if (check(res, { "comment 201": (r) => r.status === 201 })) commentsPosted.add(1);
}

export function handleSummary(data) {
  return { [`${OUT}/summary.json`]: JSON.stringify(data, null, 2), stdout: textSummary(data) };
}

// Per-endpoint p50/p95 for the measurement phase, the figures the results file reports.
function textSummary(data) {
  const lines = ["endpoint            count     p50 ms   p95 ms   p99 ms   failed"];
  for (const endpoint of ["list", "list_page2", "list_filtered", "detail", "comment"]) {
    const d = data.metrics[`http_req_duration{endpoint:${endpoint},phase:measure}`];
    const f = data.metrics[`http_req_failed{endpoint:${endpoint},phase:measure}`];
    if (!d) continue;
    const v = d.values;
    lines.push(`${endpoint.padEnd(18)} ${String(v.count).padStart(6)} ${v.med.toFixed(1).padStart(9)} ${v["p(95)"].toFixed(1).padStart(8)} ${v["p(99)"].toFixed(1).padStart(8)} ${f ? f.values.passes : "?"}`);
  }
  return lines.join("\n") + "\n";
}

// Sub-metrics per endpoint and phase, so the summary carries the measurement-phase figures on their own.
for (const endpoint of ["list", "list_page2", "list_filtered", "detail", "comment"]) {
  options.thresholds = options.thresholds ?? {};
  options.thresholds[`http_req_duration{endpoint:${endpoint},phase:measure}`] = ["max>=0"];
  // Validity gate: a repetition where 1% or more of an endpoint's measured requests failed is not a measurement.
  // k6 then exits non-zero and performance/run.sh stops.
  options.thresholds[`http_req_failed{endpoint:${endpoint},phase:measure}`] = ["rate<0.01"];
  options.thresholds[`query_count{endpoint:${endpoint},phase:measure}`] = ["max>=0"];
}
