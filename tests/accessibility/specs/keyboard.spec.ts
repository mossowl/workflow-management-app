import { expect, test, type Locator, type Page } from "@playwright/test";
import { DEMO_PASSWORD, main, resetData } from "../../e2e/specs/helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

/** Presses Tab until `target` has focus, then checks the focus is visible (R20). Fails if it takes too long. */
async function tabTo(page: Page, target: Locator, maxPresses = 40) {
  for (let presses = 0; presses < maxPresses; presses++) {
    if (await target.evaluate((element) => element === document.activeElement)) {
      const outline = await target.evaluate((element) => getComputedStyle(element).outlineStyle);
      expect(outline, "focused control shows a visible focus indicator").not.toBe("none");
      return;
    }
    await page.keyboard.press("Tab");
  }
  throw new Error(`Could not reach ${target} with the Tab key.`);
}

test("the full journey with the keyboard only, with visible focus at every step", async ({ page }) => {
  test.setTimeout(60_000);
  await page.goto("/");

  await tabTo(page, page.getByLabel("User name"));
  await page.keyboard.type("ada");
  await tabTo(page, page.getByLabel("Password"));
  await page.keyboard.type(DEMO_PASSWORD);
  await page.keyboard.press("Enter");

  await expect(main(page).getByRole("heading", { name: "Acme tickets" })).toBeVisible();
  await tabTo(page, main(page).getByRole("link", { name: "New ticket" }));
  await page.keyboard.press("Enter");

  await tabTo(page, page.getByLabel("Title"));
  await page.keyboard.type("Printer jammed");
  await tabTo(page, page.getByLabel("Assignee"));
  await page.keyboard.press("ArrowDown"); // Unassigned → Ada
  await page.keyboard.press("ArrowDown"); // → Ben
  await tabTo(page, page.getByRole("button", { name: "Create ticket" }));
  await page.keyboard.press("Enter");

  const view = main(page).getByRole("link", { name: "View “Printer jammed”" });
  await expect(view).toBeVisible();
  await tabTo(page, view);
  await page.keyboard.press("Enter");

  const article = main(page).getByRole("article");
  await expect(article.getByRole("heading", { name: "Printer jammed" })).toBeVisible();
  await tabTo(page, article.getByRole("button", { name: "Start progress" }));
  await page.keyboard.press("Enter");
  await expect(article.locator(".ticket-meta")).toContainText("In progress");

  await tabTo(page, article.getByLabel("Add a comment"));
  await page.keyboard.type("Fixed by clearing the tray.");
  await tabTo(page, article.getByRole("button", { name: "Post comment" }));
  await page.keyboard.press("Enter");
  await expect(article.locator(".comment-body")).toHaveText("Fixed by clearing the tray.");

  await tabTo(page, article.getByRole("button", { name: "Resolve" }));
  await page.keyboard.press("Enter");
  await expect(article.getByText("This ticket is resolved.")).toBeVisible();
  await expect(article.getByText("assigned it to Ben")).toBeVisible();
});
