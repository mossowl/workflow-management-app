import type { Member } from "../api/types";
import { describedBy } from "./FieldError";

/** "Unassigned" plus the organization's current members, the only valid assignees (R31). */
export function AssigneeSelect({
  id,
  members,
  value,
  onChange,
  errors,
  disabled,
}: {
  id: string;
  members: Member[];
  value: string;
  onChange: (assigneeId: string) => void;
  errors?: string[];
  disabled?: boolean;
}) {
  return (
    <select id={id} value={value} disabled={disabled} onChange={(e) => onChange(e.target.value)} {...describedBy(`${id}-error`, errors)}>
      <option value="">Unassigned</option>
      {members.map((member) => (
        <option key={member.userId} value={member.userId}>
          {member.displayName}
        </option>
      ))}
    </select>
  );
}
