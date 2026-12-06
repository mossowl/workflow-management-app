import { QueryClientProvider } from "@tanstack/react-query";
import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { createQueryClient, queryKeys } from "../api/queries";
import { StatusRegionProvider } from "../components/StatusRegion";
import { CommentForm } from "./CommentForm";

const fetchMock = vi.fn<typeof fetch>();

beforeEach(() => {
  sessionStorage.clear();
  document.cookie = "XSRF-TOKEN=token; path=/";
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
});

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

test("the comment field is disabled while posting, and cleared only after the 201", async () => {
  let finish: (response: Response) => void = () => {};
  fetchMock.mockImplementation(() => new Promise<Response>((resolve) => (finish = resolve)));
  const queryClient = createQueryClient();
  queryClient.setQueryData(queryKeys.session, { id: "ada", userName: "ada", displayName: "Ada" });
  render(
    <QueryClientProvider client={queryClient}>
      <StatusRegionProvider>
        <CommentForm orgId="acme" ticketId="t1" />
      </StatusRegionProvider>
    </QueryClientProvider>,
  );
  const field = screen.getByLabelText("Add a comment") as HTMLTextAreaElement;
  fireEvent.change(field, { target: { value: "Looking now." } });

  fireEvent.click(screen.getByRole("button", { name: "Post comment" }));

  await vi.waitFor(() => expect(field.closest("fieldset")?.disabled).toBe(true));
  expect(field.value).toBe("Looking now.");
  finish(Response.json({ id: "c1", body: "Looking now.", authorId: "ada", createdAt: "2026-10-12T10:00:00.000000Z" }, { status: 201 }));
  await vi.waitFor(() => expect(field.value).toBe(""));
  expect(field.closest("fieldset")?.disabled).toBe(false);
});
