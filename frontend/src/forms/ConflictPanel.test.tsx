import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { afterEach, expect, test, vi } from "vitest";
import { ConflictPanel, reapply } from "./ConflictPanel";

afterEach(cleanup);

const theirs = { title: "Their title", description: "Their description" };

test("reapply keeps only the fields the user changed, on top of the new version", () => {
  const base = { title: "Original", description: "Original description" };
  const mine = { title: "My title", description: "Original description" };

  expect(reapply(base, mine, theirs)).toEqual({ title: "My title", description: "Their description" });
});

test("the panel explains the conflict and offers reload and reapply", () => {
  const onReload = vi.fn();
  const onReapply = vi.fn();
  render(<ConflictPanel theirVersion={5} changedFields={["title"]} onReload={onReload} onReapply={onReapply} />);

  expect(screen.getByRole("alert").textContent).toContain("Someone else changed this ticket");
  expect(screen.getByRole("alert").textContent).toContain("version 5");
  fireEvent.click(screen.getByRole("button", { name: "Reapply my changes" }));
  fireEvent.click(screen.getByRole("button", { name: "Discard my changes and reload" }));

  expect(onReapply).toHaveBeenCalledOnce();
  expect(onReload).toHaveBeenCalledOnce();
});
