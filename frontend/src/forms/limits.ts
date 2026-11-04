import limits from "../../../contracts/limits.json";

/** Client-side copies of the server's rules (R17); the backend asserts its validators match the same file. */
export const fieldLimits = {
  titleMax: limits.ticket.title.maxLength,
  descriptionMax: limits.ticket.description.maxLength,
  commentMax: limits.comment.body.maxLength,
};

export function titleErrors(title: string): string[] {
  const value = title.trim();
  if (value.length < limits.ticket.title.minLength) return ["Enter a title."];
  if (value.length > fieldLimits.titleMax) return [`Use at most ${fieldLimits.titleMax} characters.`];
  return [];
}

export function descriptionErrors(description: string): string[] {
  return description.trim().length > fieldLimits.descriptionMax ? [`Use at most ${fieldLimits.descriptionMax} characters.`] : [];
}

export function commentErrors(body: string): string[] {
  const value = body.trim();
  if (value.length < limits.comment.body.minLength) return ["Enter a comment."];
  if (value.length > fieldLimits.commentMax) return [`Use at most ${fieldLimits.commentMax} characters.`];
  return [];
}
