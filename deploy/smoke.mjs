// The smoke test's HTTP client (U16, R27), run by deploy/smoke.sh inside the proxy's network namespace, so it
// reaches the deployment exactly as a local operator would: https on the loopback interface, verified against the
// proxy's local CA. Prints each step with its status and request ID; exits 1 at the first failure.
import https from "node:https";
import { randomUUID } from "node:crypto";
import { CookieJar } from "./cookie-jar.mjs";

const PORT = 8443;
const REQUEST_TIMEOUT_MS = 30_000; // a hung request fails the smoke test instead of hanging it
const PASSWORD = "Demo-pass-1"; // documented demo account (seed/README.md), not a secret
const ca = process.env.SMOKE_CA;
if (!ca) throw new Error("SMOKE_CA is not set");

const jars = { anon: new CookieJar(), ada: new CookieJar(), ben: new CookieJar() };

function fail(message) {
  console.error(`FAIL: ${message}`);
  process.exit(1);
}

function request(who, method, path, body, headers = {}) {
  const jar = jars[who];
  const cookie = jar.header();
  const payload = body === undefined ? undefined : JSON.stringify(body);
  return new Promise((resolve, reject) => {
    const req = https.request(
      {
        host: "127.0.0.1",
        port: PORT,
        servername: "localhost",
        ca,
        method,
        path,
        headers: {
          Host: `localhost:${PORT}`,
          ...(cookie ? { Cookie: cookie } : {}),
          ...(jar.get("XSRF-TOKEN") ? { "X-XSRF-TOKEN": decodeURIComponent(jar.get("XSRF-TOKEN")) } : {}),
          ...(payload ? { "Content-Type": "application/json", "Content-Length": Buffer.byteLength(payload) } : {}),
          ...headers,
        },
      },
      (res) => {
        let text = "";
        res.setEncoding("utf8");
        res.on("data", (chunk) => (text += chunk));
        res.on("end", () => {
          jar.record(res.headers["set-cookie"]);
          const json = (res.headers["content-type"] ?? "").includes("json");
          resolve({ status: res.statusCode, requestId: res.headers["x-request-id"], text, json });
        });
      },
    );
    req.setTimeout(REQUEST_TIMEOUT_MS, () => req.destroy(new Error(`${method} ${path}: no response within ${REQUEST_TIMEOUT_MS} ms`)));
    req.on("error", reject);
    if (payload) req.write(payload);
    req.end();
  });
}

async function step(who, label, expected, method, path, body, headers) {
  const res = await request(who, method, path, body, headers);
  console.log(`${label.padEnd(34)} ${res.status} ${method} ${path}  request-id ${res.requestId ?? "none"}`);
  if (res.status !== expected) fail(`expected ${expected}\n${res.text}`);
  return res.json && res.text ? JSON.parse(res.text) : undefined;
}

async function signIn(who) {
  await step(who, `${who}: anti-forgery token`, 204, "GET", "/api/session/antiforgery");
  await step(who, `${who}: sign in`, 200, "POST", "/api/session", { userName: who, password: PASSWORD });
  await step(who, `${who}: refresh anti-forgery token`, 204, "GET", "/api/session/antiforgery");
  // The deployment keeps the default cookie policy, Always (never SameAsRequest).
  const notSecure = jars[who].notSecure(["wma_session", "XSRF-TOKEN"]);
  if (notSecure.length) fail(`${who}'s cookies are not Secure: ${notSecure.join(", ")}`);
}

const key = () => randomUUID().replaceAll("-", "");

await step("anon", "health: ready", 200, "GET", "/health/ready");
await signIn("ada");
const acme = (await step("ada", "ada: organizations", 200, "GET", "/api/organizations")).find((o) => o.name === "Acme").id;
const ben = (await step("ada", "ada: members", 200, "GET", `/api/organizations/${acme}/members`)).find((m) => m.displayName === "Ben").userId;
const title = `Smoke ${new Date().toISOString()}`;
const ticket = await step("ada", "ada: create ticket, assign Ben", 201, "POST", `/api/organizations/${acme}/tickets`,
  { title, description: "Smoke test", assigneeId: ben }, { "Idempotency-Key": key() });
await step("ada", "ada: comment", 201, "POST", `/api/organizations/${acme}/tickets/${ticket.id}/comments`,
  { body: "Smoke comment" }, { "Idempotency-Key": key() });

await signIn("ben");
const detail = await step("ben", "ben: open ticket", 200, "GET", `/api/organizations/${acme}/tickets/${ticket.id}`);
const started = await step("ben", "ben: start progress", 200, "PATCH", `/api/organizations/${acme}/tickets/${ticket.id}`,
  { expectedVersion: detail.ticket.version, status: "in_progress" });
const resolved = await step("ben", "ben: resolve", 200, "PATCH", `/api/organizations/${acme}/tickets/${ticket.id}`,
  { expectedVersion: started.version, status: "resolved" });
if (resolved.status !== "resolved") fail(`ticket status is ${resolved.status}`);

// The worker delivers the assignment notification in the background (KTD12); allow it 30 s.
let notification;
for (let attempt = 0; attempt < 30 && !notification; attempt++) {
  const page = await step("ben", "ben: notifications", 200, "GET", `/api/organizations/${acme}/notifications`);
  notification = page.items.find((n) => n.ticketId === ticket.id && n.kind === "assigned");
  if (!notification) await new Promise((r) => setTimeout(r, 1000));
}
if (!notification) fail("no assignment notification for Ben within 30 s");
await step("ben", "ben: read notification", 204, "POST", `/api/organizations/${acme}/notifications/${notification.id}/read`);

await step("ada", "ada: sign out", 204, "DELETE", "/api/session");
await step("ada", "ada: session is gone", 401, "GET", "/api/session");
await step("ben", "ben: sign out", 204, "DELETE", "/api/session");
await step("ben", "ben: session is gone", 401, "GET", "/api/session");
console.log(`SMOKE PASS: ticket ${ticket.id} went from sign-in to resolved, notification read`);
