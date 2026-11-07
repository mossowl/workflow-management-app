import { cleanup, fireEvent, render, screen } from "@testing-library/react";
import { useState } from "react";
import { afterEach, expect, test, vi } from "vitest";
import { ApiError } from "../api/errors";
import { TicketForm, type TicketFormValues } from "./TicketForm";

afterEach(cleanup);

const members = [
  { userId: "ada", displayName: "Ada", role: "admin" as const },
  { userId: "ben", displayName: "Ben", role: "member" as const },
];

function Harness({ submit }: { submit: (values: TicketFormValues) => Promise<void> }) {
  const [values, setValues] = useState<TicketFormValues>({ title: "", description: "", assigneeId: "" });
  return <TicketForm values={values} onChange={setValues} onSubmit={submit} members={members} submitLabel="Create ticket" />;
}

test("server field errors appear next to their fields and are announced", async () => {
  const error = new ApiError(400, "validation_failed", "req-1", { title: ["Enter a title."] });
  render(<Harness submit={() => Promise.reject(error)} />);
  fireEvent.change(screen.getByLabelText("Title"), { target: { value: "Valid locally" } });

  fireEvent.click(screen.getByRole("button", { name: "Create ticket" }));

  const message = await screen.findByText("Enter a title.");
  const title = screen.getByLabelText("Title");
  expect(title.getAttribute("aria-invalid")).toBe("true");
  expect(title.getAttribute("aria-describedby")).toContain(message.id);
  expect(screen.getByRole("alert").textContent).toContain("Fix the highlighted fields");
});

test("client-side limits from contracts/limits.json stop a blank title before any request", async () => {
  let calls = 0;
  render(<Harness submit={async () => void calls++} />);
  fireEvent.change(screen.getByLabelText("Title"), { target: { value: "   " } });

  fireEvent.click(screen.getByRole("button", { name: "Create ticket" }));

  expect(await screen.findByText("Enter a title.")).toBeTruthy();
  expect(calls).toBe(0);
  expect((screen.getByLabelText("Title") as HTMLInputElement).maxLength).toBe(200);
});

test("the input survives a 503 and the error is retryable", async () => {
  render(<Harness submit={() => Promise.reject(new ApiError(503, "retryable", "req-9"))} />);
  fireEvent.change(screen.getByLabelText("Title"), { target: { value: "Printer jammed" } });
  fireEvent.change(screen.getByLabelText("Description"), { target: { value: "Tray 2" } });

  fireEvent.click(screen.getByRole("button", { name: "Create ticket" }));

  expect((await screen.findByRole("alert")).textContent).toContain("Your input is kept");
  expect((screen.getByLabelText("Title") as HTMLInputElement).value).toBe("Printer jammed");
  expect((screen.getByLabelText("Description") as HTMLTextAreaElement).value).toBe("Tray 2");
});

test("fields are disabled while saving, so nothing typed meanwhile is lost when the form resets", async () => {
  let finish: () => void = () => {};
  render(<Harness submit={() => new Promise<void>((resolve) => (finish = resolve))} />);
  fireEvent.change(screen.getByLabelText("Title"), { target: { value: "Printer jammed" } });

  fireEvent.click(screen.getByRole("button", { name: "Create ticket" }));

  expect((screen.getByLabelText("Title") as HTMLInputElement).closest("fieldset")?.disabled).toBe(true);
  finish();
  await vi.waitFor(() => expect((screen.getByLabelText("Title") as HTMLInputElement).closest("fieldset")?.disabled).toBe(false));
});

test("the assignee picker offers Unassigned and every current member", () => {
  render(<Harness submit={async () => {}} />);

  const options = Array.from((screen.getByLabelText("Assignee") as HTMLSelectElement).options).map((o) => o.text);
  expect(options).toEqual(["Unassigned", "Ada", "Ben"]);
});
