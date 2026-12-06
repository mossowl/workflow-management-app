import { useQueryClient } from "@tanstack/react-query";
import { useEffect } from "react";
import { Link, NavLink, Outlet, useNavigate, useParams } from "react-router";
import { api, refreshAntiforgeryToken } from "../api/client";
import { apiEvents, subscribe } from "../api/events";
import { organizationsQuery, queryKeys, useOrganizations, useSessionUser } from "../api/queries";
import type { Organization } from "../api/types";
import { Notice } from "../components/Notice";
import { draftStore } from "../drafts/draftStore";
import { OrgSwitcher } from "../components/OrgSwitcher";
import { UnreadBadge } from "../components/UnreadBadge";
import { RetryableError } from "../components/RetryableError";

/** The frame of every organization screen: always names the current organization (R20). */
export function AppLayout() {
  const { orgId = "" } = useParams();
  const organizations = useOrganizations();
  const user = useSessionUser().data;
  useAccessLossHandling(orgId, user?.id);
  const signOut = useSignOut();

  if (organizations.isPending) {
    return <p className="loading">Loading…</p>;
  }
  if (organizations.isError) {
    return <RetryableError error={organizations.error} onRetry={() => organizations.refetch()} what="your organizations" />;
  }
  const org = organizations.data.find((o) => o.id === orgId);
  if (!org) {
    return (
      <main className="narrow">
        <h1>Organization not found</h1>
        <p>It doesn't exist, or you don't have access to it.</p>
        <Link to="/">Choose an organization</Link>
      </main>
    );
  }

  return (
    <>
      <header className="app-header">
        <p className="current-org">
          Organization: <strong>{org.name}</strong>
        </p>
        {organizations.data.length > 1 && <OrgSwitcher organizations={organizations.data} current={org} />}
        <nav aria-label={`${org.name} sections`}>
          <NavLink end to={`/orgs/${org.id}`}>
            Tickets
          </NavLink>
          <NavLink to={`/orgs/${org.id}/members`}>Members</NavLink>
          {/* Keyed so an organization switch starts afresh instead of announcing the new count as a rise. */}
          <UnreadBadge key={org.id} orgId={org.id} />
        </nav>
        <p className="signed-in-as">Signed in as {user?.displayName}</p>
        <button type="button" onClick={signOut}>
          Sign out
        </button>
      </header>
      <main>
        <Notice />
        <Outlet context={org satisfies Organization} />
      </main>
    </>
  );
}

/**
 * An org-scoped 404 can mean the resource is gone or that the caller lost access. Re-read the organization list to
 * tell them apart (KTD15); on revocation drop that organization's cached data and explain why on the picker (R10).
 */
function useAccessLossHandling(orgId: string, userId: string | undefined) {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  useEffect(() => {
    let active = true;
    const unsubscribe = subscribe(apiEvents.orgNotFound, async (failedOrgId) => {
      if (failedOrgId !== orgId) {
        return;
      }
      const before = queryClient.getQueryData<Organization[]>(queryKeys.organizations);
      let after: Organization[];
      try {
        after = await queryClient.fetchQuery({ ...organizationsQuery, staleTime: 0 });
      } catch {
        // The check itself failed (a 401 shows the sign-in panel; anything else leaves the screen's own error).
        return;
      }
      // The user may have switched organizations or left this screen while the list was loading.
      if (!active || after.some((o) => o.id === orgId)) {
        return;
      }
      const name = before?.find((o) => o.id === orgId)?.name ?? "that organization";
      // Navigate first: a still-mounted observer would refetch removed queries.
      await navigate("/", { replace: true, state: { notice: `You no longer have access to ${name}.` } });
      queryClient.removeQueries({ queryKey: ["org", orgId] });
      if (userId) {
        draftStore.clearOrg(userId, orgId);
      }
    });
    return () => {
      active = false;
      unsubscribe();
    };
  }, [orgId, userId, queryClient, navigate]);
}

function useSignOut() {
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  return async () => {
    try {
      await api("/api/session", { method: "DELETE" });
    } catch {
      // Already signed out or expired: the outcome is the same.
    }
    queryClient.clear();
    await refreshAntiforgeryToken();
    navigate("/sign-in", { replace: true });
  };
}
