import { act, renderHook } from "@testing-library/react";
import { afterEach, beforeEach, expect, test, vi } from "vitest";
import { draftStore } from "./draftStore";
import { useDraft } from "./useDraft";

const scope = { userId: "ada", orgId: "acme", formId: "new-ticket" };

beforeEach(() => {
  sessionStorage.clear();
  vi.useFakeTimers();
});

afterEach(() => vi.useRealTimers());

test("typing is saved once after a pause, not on every keystroke", () => {
  const save = vi.spyOn(draftStore, "save");
  const { result } = renderHook(() => useDraft(scope, { title: "" }));

  act(() => {
    result.current.change({ title: "P" });
    result.current.change({ title: "Pr" });
    result.current.change({ title: "Printer" });
  });
  expect(save).not.toHaveBeenCalled();
  act(() => vi.advanceTimersByTime(300));

  expect(save).toHaveBeenCalledOnce();
  expect(draftStore.load(scope)?.values).toEqual({ title: "Printer" });
  save.mockRestore();
});

test("flush writes pending values immediately, and unmounting flushes too", () => {
  const { result, unmount } = renderHook(() => useDraft(scope, { title: "" }));

  act(() => result.current.change({ title: "Before submit" }));
  act(() => result.current.flush());
  expect(draftStore.load(scope)?.values).toEqual({ title: "Before submit" });

  act(() => result.current.change({ title: "Typed then left" }));
  unmount();
  expect(draftStore.load(scope)?.values).toEqual({ title: "Typed then left" });
});

test("after the organization's drafts are cleared, unmounting does not write the draft back", () => {
  const { result, unmount } = renderHook(() => useDraft(scope, { title: "" }));

  act(() => result.current.change({ title: "Typed just before access was lost" }));
  draftStore.clearOrg("ada", "acme");
  unmount();

  expect(draftStore.load(scope)).toBeUndefined();
});

test("reset drops a pending write, so a discarded draft is not written back", () => {
  const { result } = renderHook(() => useDraft(scope, { title: "" }));

  act(() => result.current.change({ title: "Discard me" }));
  act(() => {
    draftStore.discard(scope);
    result.current.reset({ title: "" });
  });
  act(() => vi.advanceTimersByTime(1000));

  expect(draftStore.load(scope)).toBeUndefined();
});
