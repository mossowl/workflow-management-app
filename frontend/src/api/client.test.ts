import { afterEach, beforeEach, describe, expect, test, vi } from "vitest";
import { api, safeReturnUrl } from "./client";
import { ApiError } from "./errors";

const fetchMock = vi.fn<typeof fetch>();

function setXsrfCookie(value: string) {
  document.cookie = `XSRF-TOKEN=${value}; path=/`;
}

function problem(status: number, code: string) {
  return new Response(JSON.stringify({ status, code, requestId: "req-1", title: "t" }), {
    status,
    headers: { "Content-Type": "application/problem+json" },
  });
}

beforeEach(() => {
  fetchMock.mockReset();
  vi.stubGlobal("fetch", fetchMock);
  setXsrfCookie("token-1");
});

afterEach(() => {
  vi.unstubAllGlobals();
});

function headersOf(call: number): Headers {
  return new Headers(fetchMock.mock.calls[call][1]?.headers);
}

describe("api", () => {
  test.each(["POST", "PATCH", "DELETE"])("sends X-XSRF-TOKEN on %s", async (method) => {
    fetchMock.mockResolvedValue(new Response(null, { status: 204 }));

    await api("/api/thing", { method });

    expect(headersOf(0).get("X-XSRF-TOKEN")).toBe("token-1");
  });

  test("does not send X-XSRF-TOKEN on GET", async () => {
    fetchMock.mockResolvedValue(Response.json({ ok: true }));

    await expect(api("/api/thing")).resolves.toEqual({ ok: true });

    expect(headersOf(0).has("X-XSRF-TOKEN")).toBe(false);
  });

  test("after an antiforgery 400 it refetches the token and retries once", async () => {
    fetchMock
      .mockResolvedValueOnce(problem(400, "antiforgery"))
      .mockImplementationOnce(async () => {
        setXsrfCookie("token-2");
        return new Response(null, { status: 204 });
      })
      .mockResolvedValueOnce(new Response(null, { status: 204 }));

    await api("/api/thing", { method: "DELETE" });

    expect(fetchMock.mock.calls.map((call) => call[0])).toEqual(["/api/thing", "/api/session/antiforgery", "/api/thing"]);
    expect(headersOf(2).get("X-XSRF-TOKEN")).toBe("token-2");
  });

  test("a second antiforgery 400 is not retried again", async () => {
    fetchMock
      .mockResolvedValueOnce(problem(400, "antiforgery"))
      .mockResolvedValueOnce(new Response(null, { status: 204 }))
      .mockResolvedValueOnce(problem(400, "antiforgery"));

    await expect(api("/api/thing", { method: "POST" })).rejects.toMatchObject({ status: 400, code: "antiforgery" });
    expect(fetchMock).toHaveBeenCalledTimes(3);
  });

  test("maps problem+json to a typed ApiError", async () => {
    fetchMock.mockResolvedValue(problem(409, "last_administrator"));

    const error = await api("/api/thing", { method: "DELETE" }).catch((e: unknown) => e);

    expect(error).toBeInstanceOf(ApiError);
    expect(error).toMatchObject({ status: 409, code: "last_administrator", requestId: "req-1" });
  });

  test("fetches a token first when an unsafe request has none", async () => {
    document.cookie = "XSRF-TOKEN=; expires=Thu, 01 Jan 1970 00:00:00 GMT; path=/";
    fetchMock
      .mockImplementationOnce(async () => {
        setXsrfCookie("fresh");
        return new Response(null, { status: 204 });
      })
      .mockResolvedValueOnce(new Response(null, { status: 204 }));

    await api("/api/thing", { method: "POST" });

    expect(fetchMock.mock.calls[0][0]).toBe("/api/session/antiforgery");
    expect(headersOf(1).get("X-XSRF-TOKEN")).toBe("fresh");
  });
});

describe("safeReturnUrl", () => {
  test.each([
    ["/orgs/1/members", "/orgs/1/members"],
    ["//evil.example/x", "/"],
    ["/\\evil.example", "/"],
    ["https://evil.example", "/"],
    [null, "/"],
  ])("%s -> %s", (input, expected) => {
    expect(safeReturnUrl(input)).toBe(expected);
  });
});
