import { errorCodes, toApiError } from "./errors";
import { apiEvents, emit } from "./events";

const ORG_SCOPED = /^\/api\/organizations\/([^/?]+)\//;

const UNSAFE_METHODS = new Set(["POST", "PUT", "PATCH", "DELETE"]);
const TOKEN_COOKIE = "XSRF-TOKEN";
const TOKEN_HEADER = "X-XSRF-TOKEN";

export interface ApiRequest {
  method?: string;
  body?: unknown;
  headers?: Record<string, string>;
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

  let response = await send(path, method, request);
  if (unsafe && response.status === 400) {
    const error = await toApiError(response.clone());
    if (error.code === errorCodes.antiforgery) {
      await refreshAntiforgeryToken();
      response = await send(path, method, request);
    }
  }

  if (!response.ok) {
    reportToShell(path, response.status);
    throw await toApiError(response);
  }
  if (response.status === 204) {
    return undefined as T;
  }
  return (await response.json()) as T;
}

/**
 * Every caller benefits from the shell's handling, whether the request came from a query, a mutation or a form:
 * a 401 outside the session endpoints shows sign-in-again, and an org-scoped 404 triggers the revocation check.
 */
function reportToShell(path: string, status: number) {
  if (status === 401 && !path.startsWith("/api/session")) {
    emit(apiEvents.unauthorized, undefined);
  } else if (status === 404) {
    const orgId = ORG_SCOPED.exec(path)?.[1];
    if (orgId) emit(apiEvents.orgNotFound, orgId);
  }
}

/** Tokens are bound to the signed-in identity, so refetch after sign-in, after sign-out, and after a rejection. */
export async function refreshAntiforgeryToken(): Promise<void> {
  await fetch("/api/session/antiforgery", { credentials: "same-origin" });
}

/** Only same-origin paths may be a post-sign-in destination; anything else returns home. */
export function safeReturnUrl(value: string | null | undefined): string {
  return value && value.startsWith("/") && !value.startsWith("//") && !value.startsWith("/\\") ? value : "/";
}

function send(path: string, method: string, { body, headers: extra }: ApiRequest): Promise<Response> {
  const headers = new Headers({ Accept: "application/json", ...extra });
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
