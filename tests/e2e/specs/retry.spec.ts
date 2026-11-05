import { expect, test, type Page } from "@playwright/test";
import { shortSessionURL } from "../playwright.config";
import { DEMO_PASSWORD, apiTickets, main, resetData, signIn } from "./helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

/** Lets the first ticket POST reach the server, then drops its response, as a lost connection would. */
async function loseFirstCreateResponse(page: Page) {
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
}

async function openNewTicket(page: Page, user: string) {
  await page.goto("/");
  await signIn(page, user);
  await main(page).getByRole("link", { name: "New ticket" }).click();
}

test("a create whose response is lost is retried with the same key and makes exactly one ticket", async ({ page }) => {
  // Covers AE1.
  await openNewTicket(page, "ada");
  await loseFirstCreateResponse(page);
  await page.getByLabel("Title").fill("Printer jammed");

  await page.getByRole("button", { name: "Create ticket" }).click();
  await expect(main(page).getByRole("alert")).toContainText("Your input is kept");
  await expect(page.getByLabel("Title")).toHaveValue("Printer jammed");
  await page.getByRole("button", { name: "Create ticket" }).click();

  await expect(main(page).getByText("Ticket created.")).toBeVisible();
  expect((await apiTickets(page)).map((t) => t.title)).toEqual(["Printer jammed"]);
});

test("after a lost response, editing the title before retrying shows the original and keeps the edit as a new draft", async ({ page }) => {
  await openNewTicket(page, "ada");
  await loseFirstCreateResponse(page);
  await page.getByLabel("Title").fill("Printer jammed");
  await page.getByRole("button", { name: "Create ticket" }).click();
  await expect(main(page).getByRole("alert")).toContainText("Your input is kept");

  await page.getByLabel("Title").fill("Printer jammed in tray 2");
  await page.getByRole("button", { name: "Create ticket" }).click();

  const alert = main(page).getByRole("alert");
  await expect(alert).toContainText("This ticket was already created.");
  await expect(page.getByLabel("Title")).toHaveValue("Printer jammed in tray 2");
  expect((await apiTickets(page)).map((t) => t.title)).toEqual(["Printer jammed"]);
  await alert.getByRole("link", { name: "Open the original ticket" }).click();
  await expect(main(page).getByRole("heading", { name: "Printer jammed", exact: true })).toBeVisible();
});

test.describe("against the short-session instance (20 s idle timeout)", () => {
  test.use({ baseURL: shortSessionURL });

  test("a session that expires mid-create: sign in again, resubmit, exactly one ticket", async ({ page }) => {
    test.setTimeout(60_000);
    await openNewTicket(page, "ben");
    await page.getByLabel("Title").fill("Written before lunch");
    await page.getByLabel("Description").fill("Long draft.");

    await page.waitForTimeout(22_000);
    await page.getByRole("button", { name: "Create ticket" }).click();

    const panel = page.getByRole("region", { name: "Your session has ended" });
    await expect(panel).toBeVisible();
    await panel.getByLabel("User name").fill("ben");
    await panel.getByLabel("Password").fill(DEMO_PASSWORD);
    await panel.getByRole("button", { name: "Sign in again" }).click();
    await expect(panel).toHaveCount(0);
    await expect(page.getByLabel("Title")).toHaveValue("Written before lunch");
    await expect(page.getByLabel("Description")).toHaveValue("Long draft.");
    await page.getByRole("button", { name: "Create ticket" }).click();

    await expect(main(page).getByText("Ticket created.")).toBeVisible();
    expect((await apiTickets(page)).map((t) => t.title)).toEqual(["Written before lunch"]);
  });
});
