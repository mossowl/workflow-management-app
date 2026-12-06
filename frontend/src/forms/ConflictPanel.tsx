import { useFocusOnMount } from "../components/useFocusOnMount";

export interface EditableFields {
  title: string;
  description: string;
}

/** The user's changed fields (relative to the version they edited) applied on top of the current version. */
export function reapply(base: EditableFields, mine: EditableFields, theirs: EditableFields): EditableFields {
  return {
    title: mine.title !== base.title ? mine.title : theirs.title,
    description: mine.description !== base.description ? mine.description : theirs.description,
  };
}

/**
 * Shown on a 409 version_conflict (F3, R15). The draft stays on screen; the user chooses to keep their changes on
 * the new version, or to discard them and load what is there now.
 */
export function ConflictPanel({
  theirVersion,
  changedFields,
  onReapply,
  onReload,
}: {
  theirVersion: number;
  changedFields: string[];
  onReapply: () => void;
  onReload: () => void;
}) {
  const heading = useFocusOnMount<HTMLHeadingElement>();
  return (
    <section className="panel" aria-labelledby="conflict-heading">
      <div role="alert">
        <h2 id="conflict-heading" tabIndex={-1} ref={heading}>
          Someone else changed this ticket
        </h2>
        <p>
          It is now at version {theirVersion}. Your changes to {changedFields.join(" and ")} were not saved and are still
          in the form.
        </p>
      </div>
      <button type="button" onClick={onReapply}>
        Reapply my changes
      </button>{" "}
      <button type="button" onClick={onReload}>
        Discard my changes and reload
      </button>
    </section>
  );
}
