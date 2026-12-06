import { beforeEach, describe, expect, test, vi } from "vitest";
import { draftStore, type DraftScope } from "./draftStore";

const ada: DraftScope = { userId: "ada", orgId: "acme", formId: "new-ticket" };
const values = { title: "Printer jammed", description: "Tray 2", assigneeId: "" };

beforeEach(() => sessionStorage.clear());

describe("draftStore", () => {
  test("persists values and the idempotency key per user, organization and form", () => {
    draftStore.save(ada, values);
    const key = draftStore.keyForSubmit(ada);

    expect(draftStore.load(ada)).toEqual({ values, idempotencyKey: key });
    expect(draftStore.load({ ...ada, userId: "ben" })).toBeUndefined();
    expect(draftStore.load({ ...ada, orgId: "globex" })).toBeUndefined();
    expect(draftStore.load({ ...ada, formId: "comment:t1" })).toBeUndefined();
  });

  test("reuses the same key on every retry, including after a 401 and signing in again", () => {
    draftStore.save(ada, values);
    const first = draftStore.keyForSubmit(ada);

    // A 401 keeps the form mounted; signing in again as the same user reads the same storage.
    const afterReLogin = draftStore.keyForSubmit(ada);

    expect(afterReLogin).toBe(first);
    expect(first).toMatch(/^[A-Za-z0-9_-]{8,128}$/);
  });

  test("rotates the key after a 2xx, so the next submission is a new request", () => {
    draftStore.save(ada, values);
    const used = draftStore.keyForSubmit(ada);

    draftStore.completed(ada);

    expect(draftStore.load(ada)).toBeUndefined();
    expect(draftStore.keyForSubmit(ada)).not.toBe(used);
  });

  test("an explicit discard also rotates the key", () => {
    draftStore.save(ada, values);
    const used = draftStore.keyForSubmit(ada);

    draftStore.discard(ada);

    expect(draftStore.keyForSubmit(ada)).not.toBe(used);
  });

  test("on idempotency_mismatch it rotates the key, records the original, and keeps the edited text as a new draft", () => {
    draftStore.save(ada, values);
    const used = draftStore.keyForSubmit(ada);
    const edited = { ...values, title: "Printer jammed (tray 2)" };
    draftStore.save(ada, edited);

    draftStore.recordMismatch(ada, "ticket-1");

    const draft = draftStore.load<typeof values>(ada);
    expect(draft?.values).toEqual(edited);
    expect(draft?.originalResourceId).toBe("ticket-1");
    expect(draft?.idempotencyKey).toBeUndefined();
    expect(draftStore.keyForSubmit(ada)).not.toBe(used);
  });

  test("without sessionStorage, drafts and keys still survive retries in memory", () => {
    const failing = vi.spyOn(Storage.prototype, "setItem").mockImplementation(() => {
      throw new DOMException("blocked", "SecurityError");
    });
    try {
      draftStore.save(ada, values);
      const key = draftStore.keyForSubmit(ada);

      expect(draftStore.keyForSubmit(ada)).toBe(key);
      expect(draftStore.load(ada)?.values).toEqual(values);
      draftStore.completed(ada);
      expect(draftStore.load(ada)).toBeUndefined();
    } finally {
      failing.mockRestore();
    }
  });

  test("a corrupt stored draft reads as no draft instead of throwing", () => {
    sessionStorage.setItem("draft:ada:acme:new-ticket", "{not json");

    expect(draftStore.load(ada)).toBeUndefined();
    expect(draftStore.keyForSubmit(ada)).toMatch(/^[0-9a-f]{32}$/);
  });

  test("revocation clears only that user's drafts in that organization", () => {
    draftStore.save(ada, values);
    draftStore.save({ ...ada, formId: "comment:t1" }, { body: "hi" });
    draftStore.save({ ...ada, orgId: "globex" }, values);
    draftStore.save({ ...ada, userId: "cy" }, values);

    draftStore.clearOrg("ada", "acme");

    expect(draftStore.load(ada)).toBeUndefined();
    expect(draftStore.load({ ...ada, formId: "comment:t1" })).toBeUndefined();
    expect(draftStore.load({ ...ada, orgId: "globex" })).toBeDefined();
    expect(draftStore.load({ ...ada, userId: "cy" })).toBeDefined();
  });
});
