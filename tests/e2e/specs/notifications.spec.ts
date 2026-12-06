import { expect, test } from "@playwright/test";
import { ACME, apiComment, apiCreateTicket, BEN, expectUnread, main, notificationsLink, resetData, signIn, signInAndWait } from "./helpers";

test.beforeEach(async ({ request }) => {
  await resetData(request);
});

test("Ada assigns Ben; Ben sees the unread count, opens the notification and lands on the ticket", async ({ browser }) => {
  // Covers F5 end to end: the assignment commits, the worker delivers, the reader marks it read.
  const ada = await (await browser.newContext()).newPage();
  await ada.goto("/");
  await signInAndWait(ada, "ada");
  const ticket = await apiCreateTicket(ada, "Printer jammed", { assigneeId: BEN });

  const ben = await (await browser.newContext()).newPage();
  await ben.goto("/");
  await signIn(ben, "ben");
  await expect(main(ben).getByRole("heading", { name: "Acme tickets" })).toBeVisible();
  await expectUnread(ben, 1);

  await notificationsLink(ben).click();
  const row = main(ben).getByRole("button", { name: /Ada assigned you Printer jammed/ });
  await expect(row).toContainText("Unread");
  await row.click();

  await expect(ben).toHaveURL(new RegExp(`/orgs/${ACME}/tickets/${ticket.id}$`));
  await expect(main(ben).getByRole("heading", { name: "Printer jammed" })).toBeVisible();
  await expect(notificationsLink(ben)).toHaveAccessibleName(/^Notifications$/);
});

test("mark all as read covers what was shown and is announced", async ({ browser }) => {
  const ada = await (await browser.newContext()).newPage();
  await ada.goto("/");
  await signInAndWait(ada, "ada");
  const ticket = await apiCreateTicket(ada, "Toner low", { assigneeId: BEN });
  await apiComment(ada, ticket.id, "Ordered more.");

  const ben = await (await browser.newContext()).newPage();
  await ben.goto("/");
  await signIn(ben, "ben");
  await expect(main(ben).getByRole("heading", { name: "Acme tickets" })).toBeVisible();
  await expectUnread(ben, 2);

  await notificationsLink(ben).click();
  await expect(main(ben).getByRole("button", { name: /Ada commented on Toner low/ })).toBeVisible();
  await main(ben).getByRole("button", { name: "Mark all as read" }).click();

  await expect(ben.getByTestId("status-region")).toHaveText("All notifications marked as read.");
  await expect(main(ben).getByText("Unread", { exact: true })).toHaveCount(0);
  await expectUnread(ben, 0);
});
