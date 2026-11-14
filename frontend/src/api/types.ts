export type Role = "admin" | "member";

export interface SessionUser {
  id: string;
  userName: string;
  displayName: string;
}

export interface Organization {
  id: string;
  name: string;
  role: Role;
}

export interface Member {
  userId: string;
  displayName: string;
  role: Role;
}

export type TicketStatus = "open" | "in_progress" | "resolved";

export interface Ticket {
  id: string;
  title: string;
  description: string;
  status: TicketStatus;
  assigneeId: string | null;
  createdById: string;
  version: number;
  createdAt: string;
  updatedAt: string;
}

export interface Page<T> {
  items: T[];
  nextCursor: string | null;
}

export interface Person {
  userId: string;
  displayName: string;
  formerMember: boolean;
}

export interface Comment {
  id: string;
  body: string;
  authorId: string;
  createdAt: string;
}

export interface TimelineEntry {
  id: string;
  kind: string;
  actor: Person;
  subject: Person | null;
  createdAt: string;
  payload: Record<string, unknown>;
  comment: Comment | null;
}

export interface TicketDetail {
  ticket: Ticket;
  createdBy: Person;
  timeline: Page<TimelineEntry>;
}

export const statusLabels: Record<TicketStatus, string> = {
  open: "Open",
  in_progress: "In progress",
  resolved: "Resolved",
};

/** The only transition each status allows (R12), as the action the UI offers. */
export const nextStatus: Record<TicketStatus, { status: TicketStatus; action: string } | null> = {
  open: { status: "in_progress", action: "Start progress" },
  in_progress: { status: "resolved", action: "Resolve" },
  resolved: null,
};

export interface NotificationItem {
  id: string;
  ticketId: string;
  ticketTitle: string;
  /** The event that caused it: "assigned" or "commented". */
  kind: string;
  actor: Person;
  createdAt: string;
  readAt: string | null;
}
