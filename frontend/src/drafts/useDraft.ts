import { useCallback, useEffect, useRef, useState } from "react";
import { draftStore, type DraftScope } from "./draftStore";

const SAVE_DELAY_MS = 300;

/**
 * Form values backed by the draft store. Typing saves at most every 300 ms instead of on every keystroke; pending
 * values are written before a submit (call `flush`) and when the form unmounts, so nothing typed is lost.
 */
export function useDraft<T>(scope: DraftScope, empty: T) {
  const scopeRef = useRef(scope);
  useEffect(() => {
    scopeRef.current = scope;
  });
  const [initial] = useState(() => draftStore.load<T>(scope));
  // The organization's drafts may be cleared (access lost) while this form is still mounted; a pending write from
  // before that must not bring the draft back when the form unmounts.
  const [generation] = useState(() => draftStore.generation(scope));
  const [values, setValues] = useState<T>(initial?.values ?? empty);
  const pending = useRef<{ values: T } | null>(null);
  const timer = useRef<number | undefined>(undefined);

  const flush = useCallback(() => {
    window.clearTimeout(timer.current);
    if (pending.current && draftStore.generation(scopeRef.current) === generation) {
      draftStore.save(scopeRef.current, pending.current.values);
    }
    pending.current = null;
  }, [generation]);

  useEffect(() => flush, [flush]);

  const change = useCallback(
    (next: T) => {
      setValues(next);
      pending.current = { values: next };
      window.clearTimeout(timer.current);
      timer.current = window.setTimeout(flush, SAVE_DELAY_MS);
    },
    [flush],
  );

  /** Replaces the values without saving them, dropping any pending write (after a 2xx or a discard). */
  const reset = useCallback((next: T) => {
    window.clearTimeout(timer.current);
    pending.current = null;
    setValues(next);
  }, []);

  return { initial, values, change, flush, reset };
}
