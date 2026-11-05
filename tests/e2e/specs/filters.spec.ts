import { expect, test, type Page } from "@playwright/test";
import { ACME, apiCreateTicket, main, resetData, signIn, signInAndWait, ticketLink } from "./helpers";

const BEN = "0199a000-0000-7000-8000-000000000102";

// The filter form, not the ticket detail's assignee picker, which shares the "Assignee" label at 1280px.
const filters = (page: Page) => page.getByRole("main").getByRole("search", { name: "Filter tickets" });

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("filters and the cursor live in the URL; a ticket and back returns to the same filtered page", async ({ page, context }) => {
  await page.goto("/");
  await signInAndWait(page, "ada");
  for (let i = 1; i <= 30; i++) {
    await apiCreateTicket(page, `Ben's ticket ${String(i).padStart(2, "0")}`, { assigneeId: BEN });
  }
  await apiCreateTicket(page, "Unassigned ticket");
  await page.reload();

  await filters(page).getByLabel("Assignee").selectOption({ label: "Ben" });
  await filters(page).getByLabel("Status").selectOption({ label: "Open" });
  await expect(page).toHaveURL(/assignee=.*status=open|status=open.*assignee=/);
  await expect(main(page).locator(".ticket-list li")).toHaveCount(25);
  await expect(ticketLink(page, "Unassigned ticket")).toHaveCount(0);

  await main(page).getByRole("link", { name: "Next page" }).click();
  await expect(page).toHaveURL(/cursor=/);
  await expect(main(page).locator(".ticket-list li")).toHaveCount(5);
  const pageTwo = page.url();
  await ticketLink(page, "Ben's ticket 01").click();
  await expect(main(page).getByRole("heading", { name: "Ben's ticket 01" })).toBeVisible();

  await main(page).getByRole("link", { name: "Back to tickets" }).click();
  await expect(main(page).getByRole("article")).toHaveCount(0);
  expect(page.url()).toBe(pageTwo);
  await expect(main(page).locator(".ticket-list li")).toHaveCount(5);
  await expect(filters(page).getByLabel("Assignee")).toHaveValue(BEN);

  const copy = await context.newPage();
  await copy.goto(pageTwo);
  await expect(copy.getByRole("main").locator(".ticket-list li")).toHaveCount(5);
  await expect(filters(copy).getByLabel("Status")).toHaveValue("open");
});

test("an empty organization and an empty filter result each say so", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "ada");

  await expect(main(page).getByText("No tickets yet. Create the first one.")).toBeVisible();
  await filters(page).getByLabel("Status").selectOption({ label: "Resolved" });
  await expect(main(page).getByText("No tickets match these filters.")).toBeVisible();
});

test("a direct link to a ticket works and its back link goes to the unfiltered list", async ({ page }) => {
  await page.goto("/");
  await signInAndWait(page, "ada");
  const ticket = await apiCreateTicket(page, "Direct link");

  await page.goto(`/orgs/${ACME}/tickets/${ticket.id}`);
  await expect(main(page).getByRole("heading", { name: "Direct link" })).toBeVisible();
  await main(page).getByRole("link", { name: "Back to tickets" }).click();

  await expect(page).toHaveURL(new RegExp(`/orgs/${ACME}$`));
});
