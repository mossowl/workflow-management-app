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

/** Bumped by clearOrg, so a form that was already open cannot write a draft back afterwards. */
const generations = new Map<string, number>();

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

/**
 * sessionStorage, or an in-memory map where it is unavailable (blocked storage, quota). The fallback still keeps the
 * idempotency key across retries and re-sign-in within the page, just not across a reload.
 */
const memory = new Map<string, string>();
const storage = {
  get(key: string): string | null {
    if (memory.has(key)) {
      return memory.get(key)!;
    }
    try {
      return sessionStorage.getItem(key);
    } catch {
      return null;
    }
  },
  set(key: string, value: string) {
    try {
      sessionStorage.setItem(key, value);
      memory.delete(key);
    } catch {
      memory.set(key, value);
    }
  },
  remove(key: string) {
    memory.delete(key);
    try {
      sessionStorage.removeItem(key);
    } catch {
      // Only the in-memory copy existed.
    }
  },
  keys(): string[] {
    try {
      return [...Object.keys(sessionStorage), ...memory.keys()];
    } catch {
      return [...memory.keys()];
    }
  },
};

function read<T>(scope: DraftScope): Draft<T> | undefined {
  const raw = storage.get(storageKey(scope));
  try {
    return raw ? (JSON.parse(raw) as Draft<T>) : undefined;
  } catch {
    // A corrupt value (edited by hand, truncated) is treated as no draft rather than breaking the form's render.
    return undefined;
  }
}

function write<T>(scope: DraftScope, draft: Draft<T>) {
  storage.set(storageKey(scope), JSON.stringify(draft));
}

function remove(key: string) {
  storage.remove(key);
}

/** Form drafts and their idempotency keys in sessionStorage, so a retry after any failure reuses the key. */
function forget(scope: DraftScope) {
  remove(storageKey(scope));
}

export const draftStore = {
  load: read,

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
  completed: forget,

  /** The user threw the draft away; any reserved key goes with it. */
  discard: forget,

  /**
   * The key already created something from a different payload. Treat the original as committed: drop the key,
   * remember the original for a link, and keep the edited text as a new draft.
   */
  recordMismatch(scope: DraftScope, originalResourceId: string) {
    const draft = read<unknown>(scope);
    write(scope, { values: draft?.values, originalResourceId });
  },

  /** Changes whenever clearOrg runs for this user and organization. */
  generation(scope: DraftScope): number {
    return generations.get(`${scope.userId}:${scope.orgId}`) ?? 0;
  },

  /** On revocation: drop every draft this user had in that organization (R10). */
  clearOrg(userId: string, orgId: string) {
    generations.set(`${userId}:${orgId}`, (generations.get(`${userId}:${orgId}`) ?? 0) + 1);
    const prefix = `${PREFIX}${userId}:${orgId}:`;
    storage
      .keys()
      .filter((key) => key.startsWith(prefix))
      .forEach(remove);
  },
};
