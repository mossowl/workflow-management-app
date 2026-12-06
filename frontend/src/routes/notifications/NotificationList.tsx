import { useInfiniteQuery, useMutation, useQueryClient } from "@tanstack/react-query";
import { useNavigate, useOutletContext } from "react-router";
import { api } from "../../api/client";
import { queryKeys, useUnreadCount } from "../../api/queries";
import type { NotificationItem, Organization, Page } from "../../api/types";
import { RetryableError } from "../../components/RetryableError";
import { useAnnounce } from "../../components/StatusRegion";

const relative = new Intl.RelativeTimeFormat(undefined, { numeric: "auto" });

/** "5 minutes ago", "yesterday": coarse enough to stay true while the page is open. */
export function relativeTime(iso: string, now = Date.now()): string {
  const seconds = Math.round((new Date(iso).getTime() - now) / 1000);
  const units: [Intl.RelativeTimeFormatUnit, number][] = [
    ["day", 86_400],
    ["hour", 3_600],
    ["minute", 60],
  ];
  for (const [unit, size] of units) {
    if (Math.abs(seconds) >= size) return relative.format(Math.round(seconds / size), unit);
  }
  return relative.format(seconds, "second");
}

const actions: Record<NotificationItem["kind"], string> = {
  assigned: "assigned you",
  commented: "commented on",
};

/**
 * The caller's notifications in this organization, newest first (R29). Opening one marks it read and goes to its
 * ticket; "Mark all as read" covers only what the user has seen, so anything arriving later stays unread.
 */
export function NotificationList() {
  const org = useOutletContext<Organization>();
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const announce = useAnnounce();
  const notifications = useInfiniteQuery({
    queryKey: queryKeys.notifications(org.id),
    queryFn: ({ pageParam }) =>
      api<Page<NotificationItem>>(
        `/api/organizations/${org.id}/notifications${pageParam ? `?cursor=${encodeURIComponent(pageParam)}` : ""}`,
      ),
    initialPageParam: "",
    getNextPageParam: (last) => last.nextCursor ?? undefined,
  });
  const items = notifications.data?.pages.flatMap((page) => page.items) ?? [];
  // Older unread notifications may sit on pages not loaded yet; mark-all covers them too.
  const unreadCount = useUnreadCount(org.id);
  const anyUnread = items.some((n) => n.readAt === null) || (unreadCount.data ?? 0) > 0;

  const refresh = () => {
    void queryClient.invalidateQueries({
      queryKey: queryKeys.notifications(org.id),
    });
  };
  const open = useMutation({
    mutationFn: (n: NotificationItem) =>
      api(`/api/organizations/${org.id}/notifications/${encodeURIComponent(n.id)}/read`, { method: "POST" }),
    onSuccess: async (_result, n) => {
      refresh();
      await navigate(`/orgs/${org.id}/tickets/${n.ticketId}`);
    },
  });
  const markAll = useMutation({
    mutationFn: (upToId: string) =>
      api(`/api/organizations/${org.id}/notifications/read-all`, {
        method: "POST",
        body: { upToId },
      }),
    onSuccess: () => {
      refresh();
      announce("All notifications marked as read.");
    },
  });

  return (
    <section className="notifications-pane" aria-labelledby="notifications-heading">
      <div className="list-header">
        <h2 id="notifications-heading">Notifications</h2>
        {items.length > 0 && (
          <button type="button" disabled={!anyUnread || markAll.isPending} onClick={() => markAll.mutate(items[0].id)}>
            Mark all as read
          </button>
        )}
      </div>
      {markAll.isSuccess && <p className="notice">All notifications marked as read.</p>}
      {notifications.isPending && <p className="loading">Loading notifications…</p>}
      {notifications.isError && (
        <RetryableError error={notifications.error} onRetry={() => notifications.refetch()} what="your notifications" />
      )}
      {notifications.data && items.length === 0 && <p className="empty">No notifications</p>}
      {items.length > 0 && (
        <ul className="notification-list">
          {items.map((n) => (
            <li key={n.id} className={n.readAt ? "read" : "unread"}>
              <button type="button" className="notification" disabled={open.isPending} onClick={() => open.mutate(n)}>
                {!n.readAt && <span className="unread-marker">Unread</span>}{" "}
                <span>
                  <strong>{n.actor.displayName}</strong> {actions[n.kind]} <em>{n.ticketTitle}</em>
                </span>{" "}
                <time dateTime={n.createdAt}>{relativeTime(n.createdAt)}</time>
              </button>
            </li>
          ))}
        </ul>
      )}
      {open.isError && <RetryableError error={open.error} onRetry={() => open.reset()} what="that notification" />}
      {notifications.hasNextPage && (
        <button type="button" onClick={() => notifications.fetchNextPage()} disabled={notifications.isFetchingNextPage}>
          {notifications.isFetchingNextPage ? "Loading…" : "Show older notifications"}
        </button>
      )}
    </section>
  );
}
