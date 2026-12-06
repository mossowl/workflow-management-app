import { expect, test } from "@playwright/test";
import { ACME, apiCreateTicket, main, resetData, signInAndWait, twoEditorsOnOneTicket } from "./helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("two editors from the same version: the second sees the conflict with the draft intact, reapplies, and saves", async ({ browser }) => {
  // Covers AE4.
  const { x, y } = await twoEditorsOnOneTicket(browser, "ada", "ben");
  await expect(main(y).getByLabel("Description")).toHaveValue("");

  await main(x).getByLabel("Title").fill("Printer jammed in tray 2");
  await main(x).getByRole("button", { name: "Save changes" }).click();
  await expect(main(x).locator(".ticket-meta")).toContainText("version 2");

  await main(y).getByLabel("Description").fill("Ben's notes: roller worn.");
  await main(y).getByRole("button", { name: "Save changes" }).click();

  await expect(main(y).getByRole("heading", { name: "Someone else changed this ticket" })).toBeVisible();
  await expect(main(y).getByLabel("Description")).toHaveValue("Ben's notes: roller worn.");
  await main(y).getByRole("button", { name: "Reapply my changes" }).click();
  await expect(main(y).getByLabel("Title")).toHaveValue("Printer jammed in tray 2");
  await expect(main(y).getByLabel("Description")).toHaveValue("Ben's notes: roller worn.");
  await main(y).getByRole("button", { name: "Save changes" }).click();

  await expect(main(y).locator(".ticket-meta")).toContainText("version 3");
  await x.reload();
  await expect(main(x).getByLabel("Title")).toHaveValue("Printer jammed in tray 2");
  await expect(main(x).getByLabel("Description")).toHaveValue("Ben's notes: roller worn.");
});

test("saving unchanged values says No changes and keeps the version", async ({ page }) => {
  await page.goto("/");
  await signInAndWait(page, "ada");
  const ticket = await apiCreateTicket(page, "Printer jammed");
  await page.goto(`/orgs/${ACME}/tickets/${ticket.id}`);

  await main(page).getByLabel("Title").fill("Printer jammed ");
  await main(page).getByRole("button", { name: "Save changes" }).click();

  await expect(page.getByRole("status")).toHaveText("No changes.");
  await expect(main(page).locator(".ticket-meta")).toContainText("version 1");
});
