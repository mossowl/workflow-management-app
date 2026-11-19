import { expect, type APIRequestContext, type Browser, type Page } from "@playwright/test";
import { baseURL } from "../playwright.config";

export const DEMO_PASSWORD = "Demo-pass-1";

/** Restores the demo seed through the test-only endpoint (KTD17). Both app instances share the database. */
export async function resetData(request: APIRequestContext) {
  const response = await request.post(`${baseURL}/api/test/reset`);
  expect(response.status()).toBe(204);
}

export async function signIn(page: Page, userName: string, password = DEMO_PASSWORD) {
  await page.getByLabel("User name").fill(userName);
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: /^Sign in/ }).click();
}

/** Signs in and waits until the app has a session (and a refreshed anti-forgery token), so API calls can follow. */
export async function signInAndWait(page: Page, userName: string) {
  await signIn(page, userName);
  await expect(page.getByRole("button", { name: "Sign out" }).or(page.getByRole("heading", { name: "Choose an organization" }))).toBeVisible();
}

export const orgHeading = (page: Page, org: string) => page.getByRole("heading", { level: 1, name: `${org} tickets` });

export const ACME = "0199a000-0000-7000-8000-000000000001";
export const BEN = "0199a000-0000-7000-8000-000000000102";

/** API calls from inside the signed-in browser context: same cookies, plus the anti-forgery header the SPA sends. */
async function xsrf(page: Page): Promise<Record<string, string>> {
  const token = decodeURIComponent((await page.context().cookies()).find((c) => c.name === "XSRF-TOKEN")?.value ?? "");
  return { "X-XSRF-TOKEN": token };
}

export async function apiCreateTicket(page: Page, title: string, extra: Record<string, unknown> = {}, orgId = ACME) {
  const response = await page.request.post(`/api/organizations/${orgId}/tickets`, {
    data: { title, description: "", ...extra },
    headers: { ...(await xsrf(page)), "Idempotency-Key": crypto.randomUUID() },
  });
  expect(response.status()).toBe(201);
  return (await response.json()) as { id: string; version: number };
}

export async function apiComment(page: Page, ticketId: string, body: string, orgId = ACME) {
  const response = await page.request.post(`/api/organizations/${orgId}/tickets/${ticketId}/comments`, {
    data: { body },
    headers: { ...(await xsrf(page)), "Idempotency-Key": crypto.randomUUID() },
  });
  expect(response.status()).toBe(201);
}

/** The header link to the notifications; its accessible name carries the unread count. */
export const notificationsLink = (page: Page) => page.getByRole("banner").getByRole("link", { name: /^Notifications/ });

/**
 * Waits for the background worker to deliver: the count refreshes on navigation, so this reloads until it matches.
 * `unread` 0 expects the bare name "Notifications".
 */
export async function expectUnread(page: Page, unread: number) {
  const name = unread === 0 ? /^Notifications$/ : new RegExp(`^Notifications\\s*\\(${unread} unread\\)$`);
  await expect(async () => {
    await page.reload();
    await expect(notificationsLink(page)).toHaveAccessibleName(name, { timeout: 2_000 });
  }).toPass({ timeout: 20_000 });
}

export async function apiTickets(page: Page, orgId = ACME): Promise<{ id: string; title: string; status: string }[]> {
  const response = await page.request.get(`/api/organizations/${orgId}/tickets?pageSize=100`);
  expect(response.status()).toBe(200);
  return (await response.json()).items;
}

/** The main landmark: user-visible content, without the hidden live region that repeats announcements. */
export const main = (page: Page) => page.getByRole("main");

/** Two people signed in to separate contexts, both on the same new Acme ticket (conflict scenarios). */
export async function twoEditorsOnOneTicket(browser: Browser, first: string, second: string, title = "Printer jammed") {
  const x = await (await browser.newContext()).newPage();
  await x.goto("/");
  await signInAndWait(x, first);
  const ticket = await apiCreateTicket(x, title);
  const url = `/orgs/${ACME}/tickets/${ticket.id}`;
  await x.goto(url);
  const y = await (await browser.newContext()).newPage();
  await y.goto(url);
  await signIn(y, second);
  await expect(main(y).getByRole("heading", { name: title })).toBeVisible();
  return { x, y, ticket };
}

export const ticketLink = (page: Page, title: string) => main(page).getByRole("link", { name: title, exact: true });

/**
 * A new browser context for a second (or first) user. Contexts made by hand are outside the `video` option, so the
 * recorded demo (playwright.demo.config.ts) turns recording on through DEMO_VIDEO_DIR.
 */
export function newContext(browser: Browser) {
  const dir = process.env.DEMO_VIDEO_DIR;
  return browser.newContext(dir ? { recordVideo: { dir, size: { width: 1280, height: 800 } } } : {});
}
