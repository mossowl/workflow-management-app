import { useNavigate } from "react-router";
import type { Organization } from "../api/types";

/** A native select, so it is keyboard-operable everywhere without custom key handling. */
export function OrgSwitcher({ organizations, current }: { organizations: Organization[]; current: Organization }) {
  const navigate = useNavigate();
  return (
    <div className="field inline">
      <label htmlFor="org-switcher">Switch organization</label>
      <select id="org-switcher" value={current.id} onChange={(event) => navigate(`/orgs/${event.target.value}`)}>
        {organizations.map((org) => (
          <option key={org.id} value={org.id}>
            {org.name}
          </option>
        ))}
      </select>
    </div>
  );
}
