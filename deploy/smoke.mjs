// The smoke test's HTTP client (U16, R27), run by deploy/smoke.sh inside the proxy's network namespace, so it
// reaches the deployment exactly as a local operator would: https on the loopback interface, verified against the
// proxy's local CA. Prints each step with its status and request ID; exits 1 at the first failure.
import https from "node:https";
import { randomUUID } from "node:crypto";

const PORT = 8443;
const PASSWORD = "Demo-pass-1"; // documented demo account (seed/README.md), not a secret
const ca = process.env.SMOKE_CA;
if (!ca) throw new Error("SMOKE_CA is not set");

const jars = { anon: new Map(), ada: new Map(), ben: new Map() };
// Per user: the names of the cookies the server last set with the Secure attribute.
const secureCookies = { anon: new Set(), ada: new Set(), ben: new Set() };

function fail(message) {
  console.error(`FAIL: ${message}`);
  process.exit(1);
}

function request(who, method, path, body, headers = {}) {
  const jar = jars[who];
  const cookie = [...jar].map(([name, value]) => `${name}=${value}`).join("; ");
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
          ...(jar.has("XSRF-TOKEN") ? { "X-XSRF-TOKEN": decodeURIComponent(jar.get("XSRF-TOKEN")) } : {}),
          ...(payload ? { "Content-Type": "application/json", "Content-Length": Buffer.byteLength(payload) } : {}),
          ...headers,
        },
      },
      (res) => {
        let text = "";
        res.setEncoding("utf8");
        res.on("data", (chunk) => (text += chunk));
        res.on("end", () => {
          for (const line of res.headers["set-cookie"] ?? []) {
            const [pair, ...attributes] = line.split(";");
            const [name, value] = [pair.slice(0, pair.indexOf("=")), pair.slice(pair.indexOf("=") + 1)];
            const expired = attributes.some((a) => /^\s*expires=Thu, 01 Jan 1970/i.test(a)) || value === "";
            if (expired) jar.delete(name);
            else jar.set(name, value);
            if (attributes.some((a) => a.trim().toLowerCase() === "secure")) secureCookies[who].add(name);
            else secureCookies[who].delete(name);
          }
          const json = (res.headers["content-type"] ?? "").includes("json");
          resolve({ status: res.statusCode, requestId: res.headers["x-request-id"], text, json });
        });
      },
    );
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
  for (const name of ["wma_session", "XSRF-TOKEN"]) {
    if (!secureCookies[who].has(name)) fail(`${who}'s cookie ${name} is not Secure`);
  }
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
