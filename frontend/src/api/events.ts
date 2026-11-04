type Listener<T> = (value: T) => void;

/** Cross-cutting API outcomes the shell reacts to: a lost session, and an org-scoped 404 that may mean revocation. */
export const apiEvents = {
  unauthorized: new Set<Listener<void>>(),
  orgNotFound: new Set<Listener<string>>(),
};

export function subscribe<T>(listeners: Set<Listener<T>>, listener: Listener<T>): () => void {
  listeners.add(listener);
  return () => listeners.delete(listener);
}

export function emit<T>(listeners: Set<Listener<T>>, value: T) {
  listeners.forEach((listener) => listener(value));
}
