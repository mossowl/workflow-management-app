import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen, within } from "@testing-library/react";
import { createMemoryRouter, Outlet, RouterProvider } from "react-router";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { createQueryClient, queryKeys } from "../api/queries";
import type { Organization } from "../api/types";
import { Notice } from "../components/Notice";
import { StatusRegionProvider } from "../components/StatusRegion";
import { Members } from "./Members";

const acme: Organization = { id: "acme", name: "Acme", role: "admin" };
const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  document.cookie = "XSRF-TOKEN=token; path=/";
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

function renderMembers() {
  const queryClient = createQueryClient();
  queryClient.setQueryData(queryKeys.session, { id: "ada", userName: "ada", displayName: "Ada" });
  queryClient.setQueryData(queryKeys.organizations, [acme]);
  const router = createMemoryRouter(
    [
      { path: "/", element: <Notice /> },
      { path: "/orgs/acme", element: <Outlet context={acme} />, children: [{ path: "members", element: <Members /> }] },
    ],
    { initialEntries: ["/orgs/acme/members"] },
  );
  render(
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  return { queryClient, router };
}

test("an administrator who removes herself drops the org's data and re-reads her organizations before leaving", async () => {
  let resolveOrganizations: (response: Response) => void = () => {};
  fetchMock.mockImplementation(async (input, init) => {
    const url = String(input);
    if (url.endsWith("/members") && init?.method === "GET") {
      return Response.json([
        { userId: "ada", displayName: "Ada", role: "admin" },
        { userId: "gus", displayName: "Gus", role: "admin" },
      ]);
    }
    if (url.endsWith("/members/ada") && init?.method === "DELETE") {
      return new Response(null, { status: 204 });
    }
    if (url === "/api/organizations") {
      return new Promise<Response>((resolve) => (resolveOrganizations = resolve));
    }
    throw new Error(`unexpected ${init?.method ?? "GET"} ${url}`);
  });
  const { queryClient, router } = renderMembers();

  fireEvent.click(await screen.findByRole("button", { name: "Remove Ada" }));
  fireEvent.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Remove Ada" }));

  // The organization list is refetched, and navigation waits for it.
  await vi.waitFor(() => expect(fetchMock.mock.calls.some(([url]) => url === "/api/organizations")).toBe(true));
  expect(router.state.location.pathname).toBe("/orgs/acme/members");

  resolveOrganizations(Response.json([]));

  expect(await screen.findByText("You left Acme.")).toBeTruthy();
  expect(router.state.location.pathname).toBe("/");
  expect(queryClient.getQueryData(queryKeys.organizations)).toEqual([]);
  await vi.waitFor(() => expect(queryClient.getQueryData(queryKeys.members("acme"))).toBeUndefined());
  // Nothing on screen may still observe the left organization: no request reaches it after the DELETE.
  await new Promise((resolve) => setTimeout(resolve, 50));
  const deleteAt = fetchMock.mock.calls.findIndex(([url, init]) => String(url).endsWith("/members/ada") && init?.method === "DELETE");
  const afterDelete = fetchMock.mock.calls.slice(deleteAt + 1).map(([url]) => String(url));
  expect(afterDelete.filter((url) => url.startsWith("/api/organizations/acme"))).toEqual([]);
});

test("Remove buttons are disabled while a removal is in flight", async () => {
  fetchMock.mockImplementation(async (input, init) => {
    const url = String(input);
    if (url.endsWith("/members") && init?.method === "GET") {
      return Response.json([
        { userId: "ada", displayName: "Ada", role: "admin" },
        { userId: "ben", displayName: "Ben", role: "member" },
      ]);
    }
    return new Promise<Response>(() => {});
  });
  renderMembers();

  fireEvent.click(await screen.findByRole("button", { name: "Remove Ben" }));
  fireEvent.click(within(screen.getByRole("alertdialog")).getByRole("button", { name: "Remove Ben" }));

  await vi.waitFor(() => expect((screen.getByRole("button", { name: "Remove Ada" }) as HTMLButtonElement).disabled).toBe(true));
});
