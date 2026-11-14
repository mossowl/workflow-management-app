import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, render, screen } from "@testing-library/react";
import { createMemoryRouter, RouterProvider } from "react-router";
import { afterEach, expect, test, vi } from "vitest";
import { createQueryClient, queryKeys } from "../api/queries";
import type { Organization } from "../api/types";
import { StatusRegionProvider } from "../components/StatusRegion";
import { AppLayout } from "./AppLayout";

const organizations: Organization[] = [
  { id: "acme", name: "Acme", role: "member" },
  { id: "globex", name: "Globex", role: "member" },
];

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

test("switching organizations does not announce the other organization's count as new notifications", async () => {
  vi.stubGlobal(
    "fetch",
    vi.fn<typeof fetch>(async (input) => {
      const url = String(input);
      if (url.endsWith("/acme/notifications/unread-count")) return Response.json({ count: 1 });
      if (url.endsWith("/globex/notifications/unread-count")) return Response.json({ count: 4 });
      return Response.json({});
    }),
  );
  const queryClient = createQueryClient();
  queryClient.setQueryData(queryKeys.session, { id: "cy", userName: "cy", displayName: "Cy" });
  queryClient.setQueryData(queryKeys.organizations, organizations);
  const router = createMemoryRouter([{ path: "/orgs/:orgId", element: <AppLayout /> }], {
    initialEntries: ["/orgs/acme"],
  });
  render(
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <RouterProvider router={router} />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  await screen.findByRole("link", { name: /\(1 unread\)/ });

  await router.navigate("/orgs/globex");
  await screen.findByRole("link", { name: /\(4 unread\)/ });
  // The region writes after a short delay; give a wrong announcement time to land.
  await new Promise((resolve) => setTimeout(resolve, 100));

  expect(screen.getByTestId("status-region").textContent).toBe("");
});
