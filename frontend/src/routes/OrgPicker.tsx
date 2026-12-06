import { Link, Navigate, useLocation } from "react-router";
import { useOrganizations } from "../api/queries";
import { Notice, type NoticeState } from "../components/Notice";
import { RetryableError } from "../components/RetryableError";

/** Zero organizations: an empty state. One: go straight there. Two or more: choose (F1). */
export function OrgPicker() {
  const organizations = useOrganizations();
  const state = useLocation().state as NoticeState | null;

  if (organizations.isPending) {
    return <p className="loading">Loading your organizations…</p>;
  }
  if (organizations.isError) {
    return <RetryableError error={organizations.error} onRetry={() => organizations.refetch()} what="your organizations" />;
  }
  const list = organizations.data;
  if (list.length === 1) {
    // Carry any notice along, so a revoked-access explanation is still shown after the auto-selection.
    return <Navigate to={`/orgs/${list[0].id}`} replace state={state} />;
  }
  return (
    <main className="narrow">
      <Notice />
      {list.length === 0 ? (
        <>
          <h1>No organizations</h1>
          <p>You are not a member of any organization. An administrator can add you.</p>
        </>
      ) : (
        <>
          <h1>Choose an organization</h1>
          <ul className="org-list">
            {list.map((org) => (
              <li key={org.id}>
                <Link to={`/orgs/${org.id}`}>{org.name}</Link>
              </li>
            ))}
          </ul>
        </>
      )}
    </main>
  );
}
