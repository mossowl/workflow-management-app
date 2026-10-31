import { errorCodes, toApiError } from "./errors";

const UNSAFE_METHODS = new Set(["POST", "PUT", "PATCH", "DELETE"]);
const TOKEN_COOKIE = "XSRF-TOKEN";
const TOKEN_HEADER = "X-XSRF-TOKEN";

export interface ApiRequest {
  method?: string;
  body?: unknown;
}

/**
 * Calls the same-origin API. Unsafe methods carry the anti-forgery token from the readable XSRF-TOKEN cookie in
 * X-XSRF-TOKEN (KTD5); a token rejected as stale is refetched once and the request retried. Failures throw ApiError.
 */
export async function api<T = void>(path: string, request: ApiRequest = {}): Promise<T> {
  const method = (request.method ?? "GET").toUpperCase();
  const unsafe = UNSAFE_METHODS.has(method);
  if (unsafe && readCookie(TOKEN_COOKIE) === undefined) {
    await refreshAntiforgeryToken();
  }

  let response = await send(path, method, request.body);
  if (unsafe && response.status === 400) {
    const error = await toApiError(response.clone());
    if (error.code === errorCodes.antiforgery) {
      await refreshAntiforgeryToken();
      response = await send(path, method, request.body);
    }
  }

  if (!response.ok) {
    throw await toApiError(response);
  }
  if (response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

/** Tokens are bound to the signed-in identity, so refetch after sign-in, after sign-out, and after a rejection. */
export async function refreshAntiforgeryToken(): Promise<void> {
  await fetch("/api/session/antiforgery", { credentials: "same-origin" });
}

/** Only same-origin paths may be a post-sign-in destination; anything else returns home. */
export function safeReturnUrl(value: string | null | undefined): string {
  return value && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\") ? value : "/";
}

function send(path: string, method: string, body: unknown): Promise<Response> {
  const headers = new Headers({ Accept: "application/json" });
  if (body !== undefined) {
    headers.set("Content-Type", "application/json");
  }
  const token = UNSAFE_METHODS.has(method) ? readCookie(TOKEN_COOKIE) : undefined;
  if (token !== undefined) {
    headers.set(TOKEN_HEADER, token);
  }
  return fetch(path, {
    method,
    headers,
    credentials: "same-origin",
    body: body === undefined ? undefined : JSON.stringify(body),
  });
}

function readCookie(name: string): string | undefined {
  const prefix = `${name}=`;
  const value = document.cookie
    .split("; ")
    .find((part) => part.startsWith(prefix))
    ?.slice(prefix.length);
  return value ? decodeURIComponent(value) : undefined;
}
