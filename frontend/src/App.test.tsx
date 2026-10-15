import { cleanup, render, screen } from "@testing-library/react";
import { afterEach, expect, test, vi } from "vitest";
import { App } from "./App";

afterEach(() => {
  cleanup();
  vi.unstubAllGlobals();
});

test("shows the API as ready when /health/ready answers 200", async () => {
  const fetchMock = vi.fn().mockResolvedValue(new Response("Healthy", { status: 200 }));
  vi.stubGlobal("fetch", fetchMock);

  render(<App />);

  expect(await screen.findByText("API ready")).toBeTruthy();
  expect(fetchMock).toHaveBeenCalledWith("/health/ready", expect.anything());
});

test("shows the API as unavailable with the request ID when /health/ready answers 503", async () => {
  const problem = { status: 503, code: "retryable", requestId: "req-123" };
  vi.stubGlobal(
    "fetch",
    vi.fn().mockResolvedValue(
      new Response(JSON.stringify(problem), { status: 503, headers: { "Content-Type": "application/problem+json" } }),
    ),
  );

  render(<App />);

  expect(await screen.findByText("API unavailable (request req-123)")).toBeTruthy();
});
