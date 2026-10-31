import { expect, type APIRequestContext, type Page } from "@playwright/test";
import { baseURL } from "../playwright.config";

export const DEMO_PASSWORD = "Demo-pass-1";

/** Restores the demo seed through the test-only endpoint (KTD17). Both app instances share the database. */
export async function resetData(request: APIRequestContext) {
  const response = await request.post(`${baseURL}/api/test/reset`);
  expect(response.status()).toBe(204);
}

export async function signIn(page: Page, userName: string, password = DEMO_PASSWORD) {
  await page.getByLabel("User name").fill(userName);
  await page.getByLabel("Password").fill(password);
  await page.getByRole("button", { name: /^Sign in/ }).click();
}

export const orgHeading = (page: Page, org: string) => page.getByRole("heading", { level: 1, name: `${org} tickets` });
