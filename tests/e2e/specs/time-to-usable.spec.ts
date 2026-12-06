import { writeFileSync } from "node:fs";
import { expect, test, type Page } from "@playwright/test";
import { ACME, apiCreateTicket, resetData, signInAndWait } from "./helpers";

// Time to usable content (KTD19): from the start of the navigation to the ticket list until its first row is shown
// and both filters can be used (the assignee filter holds the organization's members). Measured in the page, from
// performance.now(), so test-runner overhead is not counted.
//
// In the browser suite it runs on a small dataset and only guards against a regression. performance/run.sh runs it
// against the 10,000-ticket deployment with TTU_OUT set: then it skips the reset, takes TTU_SAMPLES samples in each
// project (1280 and 375 px) and writes them to <TTU_OUT>-<project>.json.
const perfOut = process.env.TTU_OUT;
const samples = Number(process.env.TTU_SAMPLES ?? 1);

if (perfOut) test.use({ ignoreHTTPSErrors: true }); // the deployment's local CA

async function timeToUsable(page: Page): Promise<number> {
  await page.goto(`/orgs/${ACME}`);
  const handle = await page.waitForFunction(() => {
    const row = document.querySelector<HTMLAnchorElement>(".ticket-list li a");
    const status = document.querySelector<HTMLSelectElement>("#filter-status");
    const assignee = document.querySelector<HTMLSelectElement>("#filter-assignee");
    const ready = row && row.offsetParent !== null && status && !status.disabled && assignee && !assignee.disabled && assignee.options.length > 3;
    return ready ? performance.now() : false;
  });
  return (await handle.jsonValue()) as number;
}

test("the ticket list is usable soon after navigation", async ({ page, request }) => {
  test.skip(!perfOut && test.info().project.name !== "desktop-1280", "measured once per run, at desktop width");
  if (!perfOut) {
    await resetData(request);
  }
  await page.goto("/");
  await signInAndWait(page, "ada");
  if (!perfOut) {
    for (let i = 0; i < 30; i++) await apiCreateTicket(page, `Ticket ${i}`);
  }

  const timings: number[] = [];
  for (let i = 0; i < samples; i++) timings.push(await timeToUsable(page));

  if (perfOut) {
    writeFileSync(`${perfOut}-${test.info().project.name}.json`, JSON.stringify({ project: test.info().project.name, samplesMs: timings }, null, 2));
  } else {
    expect(timings[0], "time to usable content (ms)").toBeLessThan(5_000);
  }
});
