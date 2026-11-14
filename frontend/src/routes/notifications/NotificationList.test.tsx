import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { createMemoryRouter, Outlet, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { createQueryClient, queryKeys } from "../../api/queries";
import type { NotificationItem, Organization } from "../../api/types";
import { StatusRegionProvider } from "../../components/StatusRegion";
import { NotificationList } from "./NotificationList";

const acme: Organization = { id: "acme", name: "Acme", role: "member" };
const fetchMock = vi.fn<typeof fetch>();

function item(id: string, kind: NotificationItem["kind"], readAt: string | null): NotificationItem {
  return {
    id,
    ticketId: `t-${id}`,
    ticketTitle: `Ticket ${id}`,
    kind,
    actor: { userId: "ada", displayName: "Ada", formerMember: false },
    createdAt: new Date(Date.now() - 5 * 60_000).toISOString(),
    readAt,
  };
}

beforeEach(() => {
  document.cookie = "XSRF-TOKEN=token; path=/";
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

function renderList(items: NotificationItem[], unreadCount = 0) {
  fetchMock.mockImplementation(async (input, init) => {
    const url = String(input);
    if (url.endsWith("/notifications") && init?.method === "GET") return Response.json({ items, nextCursor: null });
    if (url.includes("/read")) return new Response(null, { status: 204 });
    if (url.endsWith("/unread-count")) return Response.json({ count: unreadCount });
    throw new Error(`unexpected ${init?.method} ${url}`);
  });
  const queryClient = createQueryClient();
  queryClient.setQueryData(queryKeys.session, {
    id: "ben",
    userName: "ben",
    displayName: "Ben",
  });
  const router = createMemoryRouter(
    [
      {
        path: "/orgs/acme",
        element: <Outlet context={acme} />,
        children: [
          { path: "notifications", element: <NotificationList /> },
          { path: "tickets/:ticketId", element: <p>ticket page</p> },
        ],
      },
    ],
    { initialEntries: ["/orgs/acme/notifications"] },
  );
  render(
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  return router;
}

test("rows name the actor, the action and the ticket, and mark unread ones with text, not color", async () => {
  renderList([item("2", "commented", null), item("1", "assigned", "2026-10-12T10:00:00.000000Z")]);

  const rows = await screen.findAllByRole("listitem");
  expect(rows[0].textContent).toContain("Ada commented on Ticket 2");
  expect(within(rows[0]).getByText("Unread")).toBeTruthy();
  expect(rows[0].textContent).toMatch(/5 minutes ago/);
  expect(rows[1].textContent).toContain("Ada assigned you Ticket 1");
  expect(within(rows[1]).queryByText("Unread")).toBeNull();
});

test("an empty list says so", async () => {
  renderList([]);

  expect(await screen.findByText("No notifications")).toBeTruthy();
});

test("mark all as read sends the newest notification seen and announces it", async () => {
  renderList([item("2", "commented", null), item("1", "assigned", null)]);

  fireEvent.click(await screen.findByRole("button", { name: "Mark all as read" }));

  await vi.waitFor(() => {
    const call = fetchMock.mock.calls.find(([url]) => String(url).endsWith("/read-all"));
    expect(JSON.parse(String(call?.[1]?.body))).toEqual({ upToId: "2" });
  });
  expect(await screen.findByText("All notifications marked as read.")).toBeTruthy();
});

test("mark all as read stays available while unread notifications sit on pages not loaded yet", async () => {
  renderList([item("2", "commented", "2026-10-12T10:00:00.000000Z")], 3);

  const button = await screen.findByRole("button", { name: "Mark all as read" });
  await vi.waitFor(() => expect(button.matches(":disabled")).toBe(false));
});

test("mark all as read is disabled when nothing is unread", async () => {
  renderList([item("2", "commented", "2026-10-12T10:00:00.000000Z")], 0);

  const button = await screen.findByRole("button", { name: "Mark all as read" });
  await vi.waitFor(() => expect(button.matches(":disabled")).toBe(true));
});

test("opening a notification marks it read and then goes to its ticket", async () => {
  const router = renderList([item("7", "assigned", null)]);

  fireEvent.click(await screen.findByRole("button", { name: /Ada assigned you Ticket 7/ }));

  await vi.waitFor(() => expect(router.state.location.pathname).toBe("/orgs/acme/tickets/t-7"));
  const read = fetchMock.mock.calls.findIndex(([url]) => String(url).endsWith("/notifications/7/read"));
  expect(read).toBeGreaterThanOrEqual(0);
});
