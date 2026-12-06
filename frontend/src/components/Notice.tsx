import { useEffect } from "react";
import { useLocation } from "react-router";
import { useAnnounce } from "./StatusRegion";

export interface NoticeState {
  notice?: string;
}

/** Shows (and announces) a one-off message passed in navigation state, such as a revoked-access explanation. */
export function Notice() {
  const notice = (useLocation().state as NoticeState | null)?.notice;
  const announce = useAnnounce();
  useEffect(() => {
    if (notice) {
      announce(notice);
    }
  }, [notice, announce]);
  return notice ? <p className="notice">{notice}</p> : null;
}
