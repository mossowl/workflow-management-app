import { useIsMutating, useMutation, useQueryClient } from "@tanstack/react-query";
import { api } from "../../api/client";
import { queryKeys } from "../../api/queries";
import type { Ticket, TicketDetail, TicketStatus } from "../../api/types";

export interface TicketPatch {
  expectedVersion: number;
  title?: string;
  description?: string;
  assigneeId?: string | null;
  status?: TicketStatus;
}

/** PATCH with the version the user saw (R15). Success refreshes the ticket, its timeline, and the lists. */
export function usePatchTicket(orgId: string, ticketId: string) {
  const queryClient = useQueryClient();
  return useMutation({
    mutationKey: patchKey(orgId, ticketId),
    mutationFn: (patch: TicketPatch) =>
      api<Ticket>(`/api/organizations/${orgId}/tickets/${encodeURIComponent(ticketId)}`, { method: "PATCH", body: patch }),
    onSuccess: (ticket) => {
      showTicket(queryClient, orgId, ticket);
      void queryClient.invalidateQueries({ queryKey: queryKeys.ticket(orgId, ticketId) });
      void queryClient.invalidateQueries({ queryKey: queryKeys.ticketLists(orgId) });
    },
  });
}

const patchKey = (orgId: string, ticketId: string) => ["patch-ticket", orgId, ticketId] as const;

/**
 * True while any PATCH of this ticket is in flight, from any control. Each PATCH carries the version it saw, so
 * a second one sent before the first returns would only conflict; every control waits instead.
 */
export function usePatchInFlight(orgId: string, ticketId: string): boolean {
  return useIsMutating({ mutationKey: patchKey(orgId, ticketId) }) > 0;
}

/** Puts a ticket (from a success or from a conflict's current version) into the cached detail. */
export function showTicket(queryClient: ReturnType<typeof useQueryClient>, orgId: string, ticket: Ticket) {
  queryClient.setQueryData<TicketDetail>(queryKeys.ticket(orgId, ticket.id), (detail) => (detail ? { ...detail, ticket } : detail));
}
