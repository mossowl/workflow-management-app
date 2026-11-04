import { expect, test } from "@playwright/test";
import { ACME, apiTickets, main, resetData, signIn } from "./helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("create, assign, comment, progress, resolve, and the state persists across a reload", async ({ browser }) => {
  const adaContext = await browser.newContext();
  const ada = await adaContext.newPage();
  await ada.goto("/");
  await signIn(ada, "ada");

  await main(ada).getByRole("link", { name: "New ticket" }).click();
  await ada.getByLabel("Title").fill("Printer jammed");
  await ada.getByLabel("Description").fill("Paper stuck in tray 2.");
  await ada.getByRole("button", { name: "Create ticket" }).click();
  await main(ada).getByRole("link", { name: "View “Printer jammed”" }).click();

  const detail = main(ada).getByRole("article");
  await expect(detail.getByRole("heading", { name: "Printer jammed" })).toBeVisible();
  await detail.getByLabel("Assignee").selectOption({ label: "Ben" });
  await expect(detail.getByText("assigned it to Ben")).toBeVisible();
  await detail.getByLabel("Add a comment").fill("Ben, can you take a look?");
  await detail.getByRole("button", { name: "Post comment" }).click();
  await expect(detail.locator(".comment-body")).toHaveText("Ben, can you take a look?");
  await expect(detail.getByLabel("Add a comment")).toHaveValue("");

  const benContext = await browser.newContext();
  const ben = await benContext.newPage();
  await ben.goto(ada.url());
  await signIn(ben, "ben");
  const benDetail = main(ben).getByRole("article");
  await benDetail.getByRole("button", { name: "Start progress" }).click();
  await expect(benDetail.locator(".ticket-meta")).toContainText("In progress");
  await benDetail.getByRole("button", { name: "Resolve" }).click();
  await expect(benDetail.getByText("This ticket is resolved.")).toBeVisible();
  await expect(benDetail.getByRole("button", { name: /Start progress|Resolve/ })).toHaveCount(0);

  await ada.reload();
  const reloaded = main(ada).getByRole("article");
  await expect(reloaded.locator(".ticket-meta")).toContainText("Resolved");
  await expect(reloaded.getByLabel("Assignee")).toHaveValue(/.+/);
  await expect(reloaded.locator(".timeline > li")).toHaveText([
    /Ada \(you\) created the ticket/,
    /Ada \(you\) assigned it to Ben/,
    /Ada \(you\) commented/,
    /Ben moved it from Open to In progress/,
    /Ben moved it from In progress to Resolved/,
  ]);
  expect((await apiTickets(ada)).map((t) => [t.title, t.status])).toEqual([["Printer jammed", "resolved"]]);

  await adaContext.close();
  await benContext.close();
});

test("user text renders as text: a markup comment shows literally and runs nothing", async ({ page }) => {
  let dialogs = 0;
  page.on("dialog", (dialog) => {
    dialogs++;
    void dialog.dismiss();
  });
  await page.goto("/");
  await signIn(page, "ada");
  await main(page).getByRole("link", { name: "New ticket" }).click();
  await page.getByLabel("Title").fill("<b>Bold?</b>");
  await page.getByRole("button", { name: "Create ticket" }).click();
  await main(page).getByRole("link", { name: /^View/ }).click();

  const payload = "<img src=x onerror=alert(1)>";
  await main(page).getByLabel("Add a comment").fill(payload);
  await main(page).getByRole("button", { name: "Post comment" }).click();

  await expect(main(page).locator(".comment-body")).toHaveText(payload);
  await expect(main(page).getByRole("heading", { name: "<b>Bold?</b>" })).toBeVisible();
  await expect(main(page).locator(".comment-body img")).toHaveCount(0);
  expect(dialogs).toBe(0);
  expect(ACME).toBeTruthy();
});
