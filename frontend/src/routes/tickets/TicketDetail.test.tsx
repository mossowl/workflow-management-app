import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { createMemoryRouter, Outlet, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { createQueryClient, queryKeys } from "../../api/queries";
import type { Organization, TimelineEntry } from "../../api/types";
import { StatusRegionProvider } from "../../components/StatusRegion";
import { TicketDetail } from "./TicketDetail";

const acme: Organization = { id: "acme", name: "Acme", role: "admin" };
const ada = { userId: "ada", displayName: "Ada", formerMember: false };
const fetchMock = vi.fn<typeof fetch>();

function entry(n: number): TimelineEntry {
  return { id: `e${n}`, kind: "commented", actor: ada, subject: null, createdAt: "2026-10-12T10:00:00.000000Z", payload: {}, comment: { id: `c${n}`, body: `Comment ${n}`, authorId: "ada", createdAt: "2026-10-12T10:00:00.000000Z" } };
}

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

test("'Show more activity' loads the last page once and then disappears", async () => {
  fetchMock.mockImplementation(async (input) => {
    const url = String(input);
    if (url.endsWith("/tickets/t1")) {
      return Response.json({
        ticket: { id: "t1", title: "Printer jammed", description: "", status: "open", assigneeId: null, createdById: "ada", version: 1, createdAt: "2026-10-12T10:00:00.000000Z", updatedAt: "2026-10-12T10:00:00.000000Z" },
        createdBy: ada,
        timeline: { items: [entry(1)], nextCursor: "page-2" },
      });
    }
    if (url.includes("/timeline?cursor=page-2")) {
      return Response.json({ items: [entry(2)], nextCursor: null });
    }
    if (url.endsWith("/members")) {
      return Response.json([{ userId: "ada", displayName: "Ada", role: "admin" }]);
    }
    throw new Error(`unexpected ${url}`);
  });
  const queryClient = createQueryClient();
  queryClient.setQueryData(queryKeys.session, { id: "ada", userName: "ada", displayName: "Ada" });
  const router = createMemoryRouter(
    [{ path: "/orgs/acme", element: <Outlet context={acme} />, children: [{ path: "tickets/:ticketId", element: <TicketDetail /> }] }],
    { initialEntries: ["/orgs/acme/tickets/t1"] },
  );
  render(
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );

  fireEvent.click(await screen.findByRole("button", { name: "Show more activity" }));

  expect(await screen.findByText("Comment 2")).toBeTruthy();
  expect(screen.queryByRole("button", { name: "Show more activity" })).toBeNull();
  expect(fetchMock.mock.calls.filter(([url]) => String(url).includes("/timeline")).length).toBe(1);
});
