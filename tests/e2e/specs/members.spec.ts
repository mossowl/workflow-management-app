import { expect, test } from "@playwright/test";
import { orgHeading, resetData, signIn } from "./helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("Ada removes Ben while he has Acme open; his next action clears Acme and explains why", async ({ browser }) => {
  const benContext = await browser.newContext();
  const ben = await benContext.newPage();
  await ben.goto("/");
  await signIn(ben, "ben");
  await expect(orgHeading(ben, "Acme")).toBeVisible();

  const adaContext = await browser.newContext();
  const ada = await adaContext.newPage();
  await ada.goto("/");
  await signIn(ada, "ada");
  await ada.getByRole("link", { name: "Members" }).click();
  await ada.getByRole("button", { name: "Remove Ben" }).click();
  const dialog = ada.getByRole("alertdialog", { name: "Remove Ben from Acme?" });
  await expect(dialog).toContainText("Their assigned tickets will be unassigned.");
  await dialog.getByRole("button", { name: "Remove Ben" }).click();
  await expect(ada.getByTestId("status-region")).toHaveText("Ben was removed from Acme.");
  await expect(ada.getByRole("main").getByText("Ben", { exact: true })).toHaveCount(0);

  await ben.getByRole("link", { name: "Members" }).click();

  await expect(ben.getByRole("main").getByText("You no longer have access to Acme.")).toBeVisible();
  await expect(ben.getByRole("heading", { name: "No organizations" })).toBeVisible();
  await expect(ben.getByRole("main").getByText("Acme members")).toHaveCount(0);
  await expect(ben).toHaveURL(/\/$/);

  await adaContext.close();
  await benContext.close();
});

test("the only administrator removing herself sees an announced last-administrator error", async ({ page }) => {
  // Covers AE9.
  await page.goto("/");
  await signIn(page, "ada");
  await page.getByRole("link", { name: "Members" }).click();

  await page.getByRole("button", { name: "Remove Ada" }).click();
  await page.getByRole("alertdialog").getByRole("button", { name: "Remove Ada" }).click();

  await expect(page.getByRole("alert")).toHaveText("Acme must keep at least one administrator, so Ada can't be removed.");
  await expect(page.getByRole("main").getByText("Ada", { exact: true })).toBeVisible();
});

test("cancelling the confirmation removes nobody", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "ada");
  await page.getByRole("link", { name: "Members" }).click();

  await page.getByRole("button", { name: "Remove Cy" }).click();
  await page.getByRole("alertdialog").getByRole("button", { name: "Cancel" }).click();

  await expect(page.getByRole("alertdialog")).toHaveCount(0);
  await page.reload();
  await expect(page.getByRole("main").getByText("Cy", { exact: true })).toBeVisible();
});

test("a member who is not an administrator sees no Remove control", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "ben");
  await page.getByRole("link", { name: "Members" }).click();

  await expect(page.getByRole("main").getByText("Ada", { exact: true })).toBeVisible();
  await expect(page.getByRole("button", { name: /^Remove/ })).toHaveCount(0);
});
