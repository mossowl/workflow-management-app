import { QueryClient, queryOptions, useQuery } from "@tanstack/react-query";
import { api } from "./client";
import { isApiError } from "./errors";
import type { Member, Organization, Page, SessionUser, Ticket, TicketDetail } from "./types";

/** Org-scoped query keys start with ["org", orgId] (KTD15), so revocation can drop exactly that organization's data. */
export const queryKeys = {
  session: ["session"] as const,
  organizations: ["organizations"] as const,
  members: (orgId: string) => ["org", orgId, "members"] as const,
  ticketLists: (orgId: string) => ["org", orgId, "tickets"] as const,
  tickets: (orgId: string, query: string) => ["org", orgId, "tickets", query] as const,
  ticket: (orgId: string, ticketId: string) => ["org", orgId, "ticket", ticketId] as const,
  notifications: (orgId: string) => ["org", orgId, "notifications"] as const,
  unreadCount: (orgId: string) => ["org", orgId, "notifications", "unread-count"] as const,
};

export function createQueryClient(): QueryClient {
  return new QueryClient({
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

/** `query` is the list's API query string (filters and cursor), which also keys the cache. */
export function useTickets(orgId: string, query: string) {
  return useQuery({
    queryKey: queryKeys.tickets(orgId, query),
    queryFn: () => api<Page<Ticket>>(`/api/organizations/${orgId}/tickets${query ? `?${query}` : ""}`),
  });
}

export function useTicketDetail(orgId: string, ticketId: string) {
  return useQuery({
    queryKey: queryKeys.ticket(orgId, ticketId),
    queryFn: () => api<TicketDetail>(`/api/organizations/${orgId}/tickets/${encodeURIComponent(ticketId)}`),
  });
}

export function useUnreadCount(orgId: string) {
  return useQuery({
    queryKey: queryKeys.unreadCount(orgId),
    queryFn: () => api<{ count: number }>(`/api/organizations/${orgId}/notifications/unread-count`).then((r) => r.count),
  });
}
