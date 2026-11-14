import { QueryClientProvider } from "@tanstack/react-query";
import { act, cleanup, render, screen, waitFor } from "@testing-library/react";
import { createMemoryRouter, Outlet, RouterProvider } from "react-router";
import { afterEach, expect, test, vi } from "vitest";
import { createQueryClient, queryKeys } from "../api/queries";
import { StatusRegionProvider } from "./StatusRegion";
import { badgeText, UnreadBadge } from "./UnreadBadge";

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

test.each([
  [0, ""],
  [1, "1"],
  [99, "99"],
  [100, "99+"],
])("%s unread shows %s", (count, text) => {
  expect(badgeText(count)).toBe(text);
});

test("the link's accessible name carries the unread count", async () => {
  vi.stubGlobal(
    "fetch",
    vi.fn<typeof fetch>(async () => Response.json({ count: 3 })),
  );
  const router = createMemoryRouter([{ path: "/", element: <UnreadBadge orgId="acme" /> }]);
  render(
    <QueryClientProvider client={createQueryClient()}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  const link = await screen.findByRole("link", {
    name: /^Notifications\s*\(3 unread\)$/,
  });
  expect(link.getAttribute("href")).toBe("/orgs/acme/notifications");
});

test("a rise in the count is announced, a fall is not", async () => {
  const counts = [1, 3, 0];
  vi.stubGlobal(
    "fetch",
    vi.fn<typeof fetch>(async () => Response.json({ count: counts.shift() })),
  );
  const queryClient = createQueryClient();
  const router = createMemoryRouter([{ path: "/", element: <UnreadBadge orgId="acme" /> }]);
  render(
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  await screen.findByRole("link", { name: /\(1 unread\)/ });
  expect(screen.getByRole("status").textContent).toBe("");

  await act(() => queryClient.invalidateQueries({ queryKey: queryKeys.unreadCount("acme") }));
  await screen.findByRole("link", { name: /\(3 unread\)/ });
  await waitFor(() => expect(screen.getByRole("status").textContent).toBe("3 unread notifications."));

  await act(() => queryClient.invalidateQueries({ queryKey: queryKeys.unreadCount("acme") }));
  await screen.findByRole("link", { name: /^Notifications$/ });
  // The region writes after a short delay; give a wrongly announced fall time to land.
  await new Promise((resolve) => setTimeout(resolve, 100));
  expect(screen.getByRole("status").textContent).toBe("3 unread notifications.");
});

test("moving to another screen refetches the count", async () => {
  const counts = [1, 2];
  const fetchMock = vi.fn<typeof fetch>(async () => Response.json({ count: counts.shift() }));
  vi.stubGlobal("fetch", fetchMock);
  const router = createMemoryRouter([
    {
      path: "/",
      element: (
        <>
          <UnreadBadge orgId="acme" />
          <Outlet />
        </>
      ),
      children: [
        { index: true, element: <p>tickets</p> },
        { path: "members", element: <p>members</p> },
      ],
    },
  ]);
  render(
    <QueryClientProvider client={createQueryClient()}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  await screen.findByRole("link", { name: /\(1 unread\)/ });
  expect(fetchMock).toHaveBeenCalledTimes(1);

  await act(() => router.navigate("/members"));

  await screen.findByRole("link", { name: /\(2 unread\)/ });
  expect(fetchMock).toHaveBeenCalledTimes(2);
});
