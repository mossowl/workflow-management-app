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
  document.cookie = "XSRF-TOKEN=token; path=/";
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

const ticket = { id: "t1", title: "Printer jammed", description: "", status: "open", assigneeId: null, createdById: "ada", version: 1, createdAt: "2026-10-12T10:00:00.000000Z", updatedAt: "2026-10-12T10:00:00.000000Z" };

/** A fake API: the first timeline page, a second page served for cursor "page-2", and a configurable PATCH. */
function serve(server: { secondPage: TimelineEntry[]; patch?: () => Promise<Response> }) {
  fetchMock.mockImplementation(async (input, init) => {
    const url = String(input);
    if (url.endsWith("/tickets/t1") && init?.method === "PATCH") {
      return server.patch!();
    }
    if (url.endsWith("/tickets/t1")) {
      return Response.json({ ticket, createdBy: ada, timeline: { items: [entry(1)], nextCursor: "page-2" } });
    }
    if (url.includes("/timeline?cursor=page-2")) {
      return Response.json({ items: server.secondPage, nextCursor: null });
    }
    if (url.endsWith("/members")) {
      return Response.json([{ userId: "ada", displayName: "Ada", role: "admin" }]);
    }
    throw new Error(`unexpected ${url}`);
  });
}

function renderDetail() {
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
  return queryClient;
}

test("'Show more activity' loads the last page once and then disappears", async () => {
  serve({ secondPage: [entry(2)] });
  renderDetail();

  fireEvent.click(await screen.findByRole("button", { name: "Show more activity" }));

  expect(await screen.findByText("Comment 2")).toBeTruthy();
  expect(screen.queryByRole("button", { name: "Show more activity" })).toBeNull();
  expect(fetchMock.mock.calls.filter(([url]) => String(url).includes("/timeline")).length).toBe(1);
});

test("after every page is loaded, a new entry still appears when the ticket refreshes", async () => {
  const server = { secondPage: [entry(2)] };
  serve(server);
  const queryClient = renderDetail();
  fireEvent.click(await screen.findByRole("button", { name: "Show more activity" }));
  expect(await screen.findByText("Comment 2")).toBeTruthy();
  expect(screen.queryByRole("button", { name: "Show more activity" })).toBeNull();

  // A comment lands after the last loaded page; the ticket query refreshes, as it does after posting.
  server.secondPage = [entry(2), entry(3)];
  await queryClient.invalidateQueries({ queryKey: queryKeys.ticket("acme", "t1") });

  expect(await screen.findByText("Comment 3")).toBeTruthy();
  expect(screen.getAllByText("Comment 2")).toHaveLength(1);
});

test("while one change is saving, the edit form and the other controls are disabled", async () => {
  let finish: (response: Response) => void = () => {};
  serve({ secondPage: [], patch: () => new Promise<Response>((resolve) => (finish = resolve)) });
  renderDetail();
  const start = await screen.findByRole("button", { name: "Start progress" });

  fireEvent.click(start);

  // Inside a disabled fieldset a control's own `disabled` property stays false; :disabled reflects the fieldset.
  await vi.waitFor(() => expect(screen.getByLabelText("Title", { selector: "#edit-title" }).matches(":disabled")).toBe(true));
  expect((screen.getByLabelText("Assignee") as HTMLSelectElement).disabled).toBe(true);
  expect((screen.getByRole("button", { name: "Start progress" }) as HTMLButtonElement).disabled).toBe(true);
  finish(Response.json({ ...ticket, status: "in_progress", version: 2 }));
  await vi.waitFor(() => expect(screen.getByLabelText("Title", { selector: "#edit-title" }).matches(":disabled")).toBe(false));
});
