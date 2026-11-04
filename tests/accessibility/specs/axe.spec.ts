import AxeBuilder from "@axe-core/playwright";
import { expect, test, type Page } from "@playwright/test";
import { apiCreateTicket, main, resetData, signIn, signInAndWait } from "../../e2e/specs/helpers";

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

  await page.goto(`/orgs/0199a000-0000-7000-8000-000000000001/tickets/${ticket.id}`);
  await expect(main(page).getByRole("heading", { name: "Printer jammed" })).toBeVisible();
  await expectNoViolations(page, "detail");

  await page.goto("/orgs/0199a000-0000-7000-8000-000000000001/tickets/new");
  await page.getByRole("button", { name: "Create ticket" }).click();
  await expect(main(page).getByText("Enter a title.")).toBeVisible();
  await expectNoViolations(page, "create form with errors");
});

test("conflict panel", async ({ browser }) => {
  const x = await (await browser.newContext()).newPage();
  await x.goto("/");
  await signInAndWait(x, "ada");
  const ticket = await apiCreateTicket(x, "Printer jammed");
  const url = `/orgs/0199a000-0000-7000-8000-000000000001/tickets/${ticket.id}`;
  const y = await (await browser.newContext()).newPage();
  await y.goto(url);
  await signIn(y, "ben");
  await x.goto(url);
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
