import { QueryCache, MutationCache, QueryClient, useQuery } from "@tanstack/react-query";
import { api } from "./client";
import { isApiError } from "./errors";
import type { Member, Organization, SessionUser } from "./types";

type Listener<T> = (value: T) => void;

/** Cross-cutting API outcomes the shell reacts to: a lost session, and an org-scoped 404 that may mean revocation. */
export const apiEvents = {
  unauthorized: new Set<Listener<void>>(),
  orgNotFound: new Set<Listener<string>>(),
};

export function subscribe<T>(listeners: Set<Listener<T>>, listener: Listener<T>): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

/** Org-scoped query keys start with ["org", orgId] (KTD15), so revocation can drop exactly that organization's data. */
export const queryKeys = {
  session: ["session"] as const,
  organizations: ["organizations"] as const,
  members: (orgId: string) => ["org", orgId, "members"] as const,
};

function report(error: Error, orgId: string | undefined) {
  if (isApiError(error, 401)) {
    apiEvents.unauthorized.forEach((listener) => listener());
  } else if (isApiError(error, 404) && orgId) {
    apiEvents.orgNotFound.forEach((listener) => listener(orgId));
  }
}

export function createQueryClient(): QueryClient {
  return new QueryClient({
    queryCache: new QueryCache({
      onError: (error, query) => report(error, query.queryKey[0] === "org" ? String(query.queryKey[1]) : undefined),
    }),
    mutationCache: new MutationCache({
      onError: (error, _variables, _context, mutation) => report(error, mutation.meta?.orgId as string | undefined),
    }),
    defaultOptions: {
      queries: {
        // Client errors are answers, not glitches; only retry what might succeed next time.
        retry: (failureCount, error) => !(isApiError(error) && error.status < 500) && failureCount < 2,
        refetchOnWindowFocus: false,
      },
    },
  });
}

export function fetchSessionUser(): Promise<SessionUser | null> {
  return api<SessionUser>("/api/session").catch((error: unknown) => {
    if (isApiError(error, 401)) {
      return null;
    }
    throw error;
  });
}

export function fetchOrganizations(): Promise<Organization[]> {
  return api<Organization[]>("/api/organizations");
}

export function useSessionUser() {
  return useQuery({ queryKey: queryKeys.session, queryFn: fetchSessionUser, staleTime: Infinity });
}

export function useOrganizations() {
  return useQuery({ queryKey: queryKeys.organizations, queryFn: fetchOrganizations });
}

export function useMembers(orgId: string) {
  return useQuery({
    queryKey: queryKeys.members(orgId),
    queryFn: () => api<Member[]>(`/api/organizations/${orgId}/members`),
  });
}
