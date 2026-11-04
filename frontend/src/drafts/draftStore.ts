/** Which form a draft belongs to. Drafts are only ever restored for the same user (KTD15). */
export interface DraftScope {
  userId: string;
  orgId: string;
  formId: string;
}

export interface Draft<T> {
  values: T;
  /** Minted on the first submit and reused by every retry until a 2xx or an explicit discard. */
  idempotencyKey?: string;
  /** Set after a 409 idempotency_mismatch: the resource the key already created. */
  originalResourceId?: string;
}

const PREFIX = "draft:";

/**
 * 128 random bits as 32 hex characters. crypto.randomUUID() exists only in secure contexts, and the app may be served
 * over plain HTTP on a private network; getRandomValues works everywhere.
 */
function newIdempotencyKey(): string {
  return Array.from(crypto.getRandomValues(new Uint8Array(16)), (byte) => byte.toString(16).padStart(2, "0")).join("");
}

function storageKey({ userId, orgId, formId }: DraftScope) {
  return `${PREFIX}${userId}:${orgId}:${formId}`;
}

function read<T>(scope: DraftScope): Draft<T> | undefined {
  try {
    const raw = sessionStorage.getItem(storageKey(scope));
    return raw ? (JSON.parse(raw) as Draft<T>) : undefined;
  } catch {
    return undefined;
  }
}

function write<T>(scope: DraftScope, draft: Draft<T>) {
  try {
    sessionStorage.setItem(storageKey(scope), JSON.stringify(draft));
  } catch {
    // Storage unavailable (private mode, quota): the draft lives only in component state.
  }
}

function remove(key: string) {
  try {
    sessionStorage.removeItem(key);
  } catch {
    // See write().
  }
}

/** Form drafts and their idempotency keys in sessionStorage, so a retry after any failure reuses the key. */
export const draftStore = {
  load<T>(scope: DraftScope): Draft<T> | undefined {
    return read<T>(scope);
  },

  save<T>(scope: DraftScope, values: T) {
    write(scope, { ...read<T>(scope), values });
  },

  /** The key for this submission: the draft's existing one, or a fresh one stored before the request is sent. */
  keyForSubmit(scope: DraftScope): string {
    const draft = read<unknown>(scope);
    if (draft?.idempotencyKey) {
      return draft.idempotencyKey;
    }
    const key = newIdempotencyKey();
    write(scope, { values: draft?.values, ...draft, idempotencyKey: key });
    return key;
  },

  /** After a 2xx: the draft is done, and the next submission is a new request with a new key. */
  completed(scope: DraftScope) {
    remove(storageKey(scope));
  },

  discard(scope: DraftScope) {
    remove(storageKey(scope));
  },

  /**
   * The key already created something from a different payload. Treat the original as committed: drop the key,
   * remember the original for a link, and keep the edited text as a new draft.
   */
  recordMismatch(scope: DraftScope, originalResourceId: string) {
    const draft = read<unknown>(scope);
    write(scope, { values: draft?.values, originalResourceId });
  },

  /** On revocation: drop every draft this user had in that organization (R10). */
  clearOrg(userId: string, orgId: string) {
    const prefix = `${PREFIX}${userId}:${orgId}:`;
    try {
      Object.keys(sessionStorage)
        .filter((key) => key.startsWith(prefix))
        .forEach(remove);
    } catch {
      // See write().
    }
  },
};
