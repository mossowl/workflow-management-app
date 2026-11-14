import { useQueryClient } from "@tanstack/react-query";
import { useEffect, useRef } from "react";
import { NavLink, useLocation } from "react-router";
import { queryKeys, useUnreadCount } from "../api/queries";
import { useAnnounce } from "./StatusRegion";

/** The visible count: nothing at zero, "99+" above 99. */
export function badgeText(count: number): string {
  if (count <= 0) return "";
  return count > 99 ? "99+" : String(count);
}

/**
 * The header's link to the notifications, with the organization's unread count (R29). The count refreshes on every
 * route change. Only a rise is announced: a fall follows the user's own action, which announces itself.
 */
export function UnreadBadge({ orgId }: { orgId: string }) {
  const queryClient = useQueryClient();
  const { pathname } = useLocation();
  const unread = useUnreadCount(orgId);
  const announce = useAnnounce();
  const previous = useRef<number | undefined>(undefined);
  const lastPathname = useRef(pathname);
  const count = unread.data ?? 0;

  // The query fetches on mount; refetch only when the user moves on.
  useEffect(() => {
    if (lastPathname.current === pathname) return;
    lastPathname.current = pathname;
    void queryClient.invalidateQueries({ queryKey: queryKeys.unreadCount(orgId) });
  }, [pathname, orgId, queryClient]);

  useEffect(() => {
    if (unread.data === undefined) return;
    if (previous.current !== undefined && unread.data > previous.current) {
      announce(unread.data === 1 ? "1 unread notification." : `${unread.data} unread notifications.`);
    }
    previous.current = unread.data;
  }, [unread.data, announce]);

  return (
    <NavLink to={`/orgs/${orgId}/notifications`} className="notifications-link">
      Notifications
      {count > 0 && (
        <>
          <span className="badge" aria-hidden="true">
            {badgeText(count)}
          </span>
          <span className="visually-hidden">{` (${count} unread)`}</span>
        </>
      )}
    </NavLink>
  );
}
