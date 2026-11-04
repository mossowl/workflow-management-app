/** A field's error messages, referenced from the control by aria-describedby. */
export function FieldError({ id, messages }: { id: string; messages?: string[] }) {
  if (!messages?.length) {
    return null;
  }
  return (
    <p id={id} className="field-error">
      {messages.join(" ")}
    </p>
  );
}

export function describedBy(id: string, messages?: string[]): { "aria-invalid"?: true; "aria-describedby"?: string } {
  return messages?.length ? { "aria-invalid": true, "aria-describedby": id } : {};
}
