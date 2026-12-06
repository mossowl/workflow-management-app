import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { shortSessionURL } from "../../e2e/playwright.config";
import { ACME, apiComment, apiCreateTicket, BEN, expectUnread, main, notificationsLink, resetData, signIn, signInAndWait, twoEditorsOnOneTicket } from "../../e2e/specs/helpers";

// WCAG 2.1 AA (KTD17). Runs in both Playwright projects, so every state is checked at 375px and 1280px.
const TAGS = ["wcag2a", "wcag2aa", "wcag21a", "wcag21aa"];

async function expectNoViolations(page: Page, state: string) {
  const results = await new AxeBuilder({ page }).withTags(TAGS).analyze();
  const summary = results.violations.map((v) => `${v.id}: ${v.nodes.map((n) => n.target.join(" ")).join(", ")}`);
  expect(summary, `axe violations in state "${state}"`).toEqual([]);
}

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("sign-in, with and without an error", async ({ page }) => {
  await page.goto("/sign-in");
  await expect(page.getByRole("heading", { name: "Sign in to Workflow" })).toBeVisible();
  await expectNoViolations(page, "sign-in");

  await signIn(page, "ada", "Wrong-pass-1");
  await expect(page.getByRole("alert")).toBeVisible();
  await expectNoViolations(page, "sign-in error");
});

test("organization picker", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "cy");
  await expect(main(page).getByRole("heading", { name: "Choose an organization" })).toBeVisible();
  await expectNoViolations(page, "picker");
});

test("ticket list empty and filled, ticket detail, and the create form with errors", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "ada");
  await expect(main(page).getByText("No tickets yet. Create the first one.")).toBeVisible();
  await expectNoViolations(page, "list empty");

  const ticket = await apiCreateTicket(page, "Printer jammed");
  await apiCreateTicket(page, "Toner low");
  await page.reload();
  await expect(main(page).locator(".ticket-list li")).toHaveCount(2);
  await expectNoViolations(page, "list filled");

  await page.goto(`/orgs/${ACME}/tickets/${ticket.id}`);
  await expect(main(page).getByRole("heading", { name: "Printer jammed" })).toBeVisible();
  await expectNoViolations(page, "detail");

  await page.goto(`/orgs/${ACME}/tickets/new`);
  await page.getByRole("button", { name: "Create ticket" }).click();
  await expect(main(page).getByText("Enter a title.")).toBeVisible();
  await expectNoViolations(page, "create form with errors");
});

test("conflict panel", async ({ browser }) => {
  const { x, y } = await twoEditorsOnOneTicket(browser, "ada", "ben");
  await main(x).getByLabel("Title").fill("Changed by Ada");
  await main(x).getByRole("button", { name: "Save changes" }).click();
  await expect(main(x).locator(".ticket-meta")).toContainText("version 2");

  await main(y).getByLabel("Title").fill("Changed by Ben");
  await main(y).getByRole("button", { name: "Save changes" }).click();
  await expect(main(y).getByRole("heading", { name: "Someone else changed this ticket" })).toBeVisible();
  await expectNoViolations(y, "conflict panel");
});

test("members screen with the removal confirmation and the last-administrator error", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "ada");
  await page.getByRole("link", { name: "Members" }).click();
  await expect(main(page).getByRole("heading", { name: "Acme members" })).toBeVisible();
  await expectNoViolations(page, "members");

  await main(page).getByRole("button", { name: "Remove Ada" }).click();
  await expect(main(page).getByRole("alertdialog")).toBeVisible();
  await expectNoViolations(page, "removal confirmation");

  await main(page).getByRole("alertdialog").getByRole("button", { name: "Remove Ada" }).click();
  await expect(main(page).getByRole("alert")).toContainText("must keep at least one administrator");
  await expectNoViolations(page, "last-administrator error");
});

test("revoked-access notice", async ({ browser }) => {
  const ben = await (await browser.newContext()).newPage();
  await ben.goto("/");
  await signIn(ben, "ben");
  await expect(main(ben).getByRole("heading", { name: "Acme tickets" })).toBeVisible();
  const ada = await (await browser.newContext()).newPage();
  await ada.goto("/");
  await signIn(ada, "ada");
  await ada.getByRole("link", { name: "Members" }).click();
  await main(ada).getByRole("button", { name: "Remove Ben" }).click();
  await main(ada).getByRole("alertdialog").getByRole("button", { name: "Remove Ben" }).click();
  await expect(main(ada).getByText("Ben", { exact: true })).toHaveCount(0);

  await ben.getByRole("link", { name: "Members" }).click();
  await expect(main(ben).getByText("You no longer have access to Acme.")).toBeVisible();
  await expectNoViolations(ben, "revoked notice");
});

test("the duplicate-create (idempotency mismatch) notice", async ({ page }) => {
  await page.goto("/");
  await signInAndWait(page, "ada");
  await page.goto(`/orgs/${ACME}/tickets/new`);
  let lost = false;
  await page.route("**/api/organizations/*/tickets", async (route) => {
    if (route.request().method() === "POST" && !lost) {
      lost = true;
      await route.fetch();
      await route.abort("failed");
      return;
    }
    await route.continue();
  });
  await page.getByLabel("Title").fill("Printer jammed");
  await page.getByRole("button", { name: "Create ticket" }).click();
  await expect(main(page).getByRole("alert")).toContainText("Your input is kept");
  await page.getByLabel("Title").fill("Printer jammed in tray 2");
  await page.getByRole("button", { name: "Create ticket" }).click();
  await expect(main(page).getByRole("alert")).toContainText("This ticket was already created.");
  await expectNoViolations(page, "mismatch notice");
});

test("notifications empty, filled and failed to load", async ({ browser }) => {
  const ben = await (await browser.newContext()).newPage();
  await ben.goto("/");
  await signInAndWait(ben, "ben");
  await notificationsLink(ben).click();
  await expect(main(ben).getByText("No notifications")).toBeVisible();
  await expectNoViolations(ben, "notifications empty");

  const ada = await (await browser.newContext()).newPage();
  await ada.goto("/");
  await signInAndWait(ada, "ada");
  const ticket = await apiCreateTicket(ada, "Printer jammed", { assigneeId: BEN });
  await apiComment(ada, ticket.id, "Looking into it.");
  await expectUnread(ben, 2);
  await expect(main(ben).getByRole("button", { name: /Ada commented on Printer jammed/ })).toBeVisible();
  await expectNoViolations(ben, "notifications filled");

  await ben.route("**/api/organizations/*/notifications", (route) => route.fulfill({ status: 503 }));
  await ben.reload();
  await expect(main(ben).getByRole("alert")).toBeVisible();
  await expectNoViolations(ben, "notifications failed");
});

test.describe("against the short-session instance (20 s idle timeout)", () => {
  test.use({ baseURL: shortSessionURL });

  test("the session-expired panel", async ({ page }) => {
    test.setTimeout(60_000);
    await page.goto("/");
    await signInAndWait(page, "ben");
    await page.waitForTimeout(22_000);
    await page.getByRole("link", { name: "Members" }).click();
    await expect(page.getByRole("region", { name: "Your session has ended" })).toBeVisible();
    await expectNoViolations(page, "session-expired panel");
  });
});
