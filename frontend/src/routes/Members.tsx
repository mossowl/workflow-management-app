import { useMutation, useQueryClient } from "@tanstack/react-query";
import { useState } from "react";
import { useNavigate, useOutletContext } from "react-router";
import { api } from "../api/client";
import { errorCodes, isApiError } from "../api/errors";
import { organizationsQuery, queryKeys, useMembers, useSessionUser } from "../api/queries";
import type { Member, Organization } from "../api/types";
import { RetryableError } from "../components/RetryableError";
import { useAnnounce } from "../components/StatusRegion";
import { useFocusOnMount } from "../components/useFocusOnMount";
import { draftStore } from "../drafts/draftStore";

/** Current members (R31). Administrators can remove a membership after confirming its effect (R9, R30). */
export function Members() {
  const org = useOutletContext<Organization>();
  const members = useMembers(org.id);
  const me = useSessionUser().data;
  const queryClient = useQueryClient();
  const navigate = useNavigate();
  const announce = useAnnounce();
  const [confirming, setConfirming] = useState<Member | null>(null);
  const [error, setError] = useState<string | null>(null);
  const isAdmin = org.role === "admin";

  const remove = useMutation({
    mutationFn: (member: Member) => api(`/api/organizations/${org.id}/members/${member.userId}`, { method: "DELETE" }),
    onSuccess: async (_result, member) => {
      setConfirming(null);
      if (member.userId === me?.id) {
        // Leaving: re-read the organization list before navigating, so the picker never routes back in from a
        // stale cached list, then drop this organization's data once nothing on screen observes it.
        await queryClient.fetchQuery({ ...organizationsQuery, staleTime: 0 }).catch(() => undefined);
        await navigate("/", { replace: true, state: { notice: `You left ${org.name}.` } });
        queryClient.removeQueries({ queryKey: ["org", org.id] });
        draftStore.clearOrg(member.userId, org.id);
        return;
      }
      announce(`${member.displayName} was removed from ${org.name}.`);
      void queryClient.invalidateQueries({ queryKey: queryKeys.members(org.id) });
    },
    onError: (caught, member) => {
      setConfirming(null);
      if (isApiError(caught, 409) && caught.code === errorCodes.lastAdministrator) {
        setError(`${org.name} must keep at least one administrator, so ${member.displayName} can't be removed.`);
      } else if (isApiError(caught, 403)) {
        setError("Only administrators can remove members.");
      } else if (isApiError(caught, 404)) {
        // Already gone, or we lost access; the layout handles the latter. Show the current list either way.
        void queryClient.invalidateQueries({ queryKey: queryKeys.members(org.id) });
      } else if (!isApiError(caught, 401)) {
        setError(`Removing ${member.displayName} failed. Try again.`);
      }
    },
  });

  return (
    <>
      <h1>{org.name} members</h1>
      {error && (
        <p role="alert" className="error">
          {error}
        </p>
      )}
      {members.isPending && <p className="loading">Loading members…</p>}
      {members.isError && <RetryableError error={members.error} onRetry={() => members.refetch()} what="the members" />}
      {members.data && (
        <ul className="member-list">
          {members.data.map((member) => (
            <li key={member.userId}>
              <span>{member.displayName}</span> <span className="role">{member.role === "admin" ? "Administrator" : "Member"}</span>
              {isAdmin && (
                <button
                  type="button"
                  disabled={remove.isPending}
                  aria-label={`Remove ${member.displayName}`}
                  onClick={() => {
                    setError(null);
                    setConfirming(member);
                  }}
                >
                  Remove
                </button>
              )}
            </li>
          ))}
        </ul>
      )}
      {confirming && (
        <ConfirmRemoval
          member={confirming}
          org={org}
          pending={remove.isPending}
          onConfirm={() => remove.mutate(confirming)}
          onCancel={() => setConfirming(null)}
        />
      )}
    </>
  );
}

function ConfirmRemoval({
  member,
  org,
  pending,
  onConfirm,
  onCancel,
}: {
  member: Member;
  org: Organization;
  pending: boolean;
  onConfirm: () => void;
  onCancel: () => void;
}) {
  const heading = useFocusOnMount<HTMLHeadingElement>(member.userId);
  return (
    <section role="alertdialog" aria-labelledby="confirm-removal-heading" aria-describedby="confirm-removal-effect" className="panel">
      <h2 id="confirm-removal-heading" tabIndex={-1} ref={heading}>
        Remove {member.displayName} from {org.name}?
      </h2>
      <p id="confirm-removal-effect">
        {member.displayName} will lose access to {org.name}. Their assigned tickets will be unassigned.
      </p>
      <button type="button" onClick={onConfirm} disabled={pending}>
        Remove {member.displayName}
      </button>{" "}
      <button type="button" onClick={onCancel}>
        Cancel
      </button>
    </section>
  );
}
