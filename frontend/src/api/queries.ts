import { QueryCache, MutationCache, QueryClient, queryOptions, useQuery } from "@tanstack/react-query";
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

/** Revocation checks fetch this with staleTime 0, so a short cache here never hides lost access. */
export const organizationsQuery = queryOptions({
  queryKey: queryKeys.organizations,
  queryFn: () => api<Organization[]>("/api/organizations"),
  staleTime: 30_000,
});

/** Starts a fresh client-side session: nothing cached by a previous user may survive into it. */
export function startSession(queryClient: QueryClient, user: SessionUser) {
  queryClient.clear();
  queryClient.setQueryData(queryKeys.session, user);
}

export function useSessionUser() {
  return useQuery({ queryKey: queryKeys.session, queryFn: fetchSessionUser, staleTime: Infinity });
}

export function useOrganizations() {
  return useQuery(organizationsQuery);
}

export function useMembers(orgId: string) {
  return useQuery({
    queryKey: queryKeys.members(orgId),
    queryFn: () => api<Member[]>(`/api/organizations/${orgId}/members`),
  });
}
