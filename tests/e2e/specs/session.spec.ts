import { expect, test } from "@playwright/test";
import { shortSessionURL } from "../playwright.config";
import { DEMO_PASSWORD, orgHeading, resetData, signIn } from "./helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("Cy signs in, sees both organizations, picks Globex and lands on Globex", async ({ page }) => {
  await page.goto("/");
  await expect(page).toHaveURL(/\/sign-in\?returnUrl=/);
  await signIn(page, "cy");

  await expect(page.getByRole("heading", { name: "Choose an organization" })).toBeVisible();
  await expect(page.getByRole("link", { name: "Acme" })).toBeVisible();
  await page.getByRole("link", { name: "Globex" }).click();

  await expect(orgHeading(page, "Globex")).toBeVisible();
  await expect(page.locator(".current-org")).toHaveText("Organization: Globex");
});

test("a user with one organization goes straight to it, and sees no switcher", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "ben");

  await expect(orgHeading(page, "Acme")).toBeVisible();
  await expect(page.getByLabel("Switch organization")).toHaveCount(0);
});

test("Cy switches from Acme to Globex with the keyboard and sees only Globex data", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "cy");
  await page.getByRole("link", { name: "Acme" }).click();
  await page.getByRole("link", { name: "Members" }).click();
  await expect(page.getByRole("main").getByText("Ada", { exact: true })).toBeVisible();

  const switcher = page.getByLabel("Switch organization");
  await switcher.focus();
  await page.keyboard.press("ArrowDown");

  await expect(orgHeading(page, "Globex")).toBeVisible();
  await page.getByRole("link", { name: "Members" }).click();
  await expect(page.getByRole("heading", { name: "Globex members" })).toBeVisible();
  await expect(page.getByRole("main").getByText("Gus", { exact: true })).toBeVisible();
  await expect(page.getByRole("main").getByText("Ada", { exact: true })).toHaveCount(0);
  await expect(page.getByRole("main").getByText("Ben", { exact: true })).toHaveCount(0);
});

test("after signing out, another user signing in sees none of the previous user's data", async ({ page }) => {
  await page.goto("/");
  await signIn(page, "cy");
  await page.getByRole("link", { name: "Globex" }).click();
  await page.getByRole("link", { name: "Members" }).click();
  await expect(page.getByRole("main").getByText("Hana", { exact: true })).toBeVisible();

  await page.getByRole("button", { name: "Sign out" }).click();
  await expect(page).toHaveURL(/\/sign-in$/);
  await signIn(page, "ben");

  await expect(orgHeading(page, "Acme")).toBeVisible();
  // Page-wide on purpose: Globex must not appear anywhere, header and switcher included.
  await expect(page.getByText("Globex")).toHaveCount(0);
  await page.getByRole("link", { name: "Members" }).click();
  await expect(page.getByRole("main").getByText("Ben", { exact: true })).toBeVisible();
  await expect(page.getByRole("main").getByText("Hana", { exact: true })).toHaveCount(0);
});

test("wrong credentials show an announced error", async ({ page }) => {
  await page.goto("/sign-in");
  await signIn(page, "ada", "Wrong-pass-1");

  await expect(page.getByRole("alert")).toHaveText("The user name or password is incorrect.");
});

test.describe("against the short-session instance (20 s idle timeout)", () => {
  test.use({ baseURL: shortSessionURL });

  test("an expired session shows sign-in-again on the next navigation and returns to the same URL", async ({ page }) => {
    test.setTimeout(60_000);
    await page.goto("/");
    await signIn(page, "ben");
    await expect(orgHeading(page, "Acme")).toBeVisible();

    await page.waitForTimeout(22_000);
    await page.getByRole("link", { name: "Members" }).click();

    const panel = page.getByRole("region", { name: "Your session has ended" });
    await expect(panel).toBeVisible();
    const membersUrl = page.url();
    expect(membersUrl).toMatch(/\/members$/);
    await panel.getByLabel("User name").fill("ben");
    await panel.getByLabel("Password").fill(DEMO_PASSWORD);
    await panel.getByRole("button", { name: "Sign in again" }).click();

    await expect(panel).toHaveCount(0);
    expect(page.url()).toBe(membersUrl);
    await expect(page.getByRole("heading", { name: "Acme members" })).toBeVisible();
    await expect(page.getByRole("main").getByText("Ada", { exact: true })).toBeVisible();
  });
});
