import { defineConfig, devices } from "@playwright/test";

// The app is reached through compose network aliases, never the service name `app`: Chromium treats single-label
// hosts such as `app` and `dev` as HSTS-preloaded TLDs and forces HTTPS
// (docs/solutions/test-failures/chromium-hsts-preload-breaks-compose-host-app.md).
export const baseURL = process.env.BASE_URL ?? "http://wma-web:8080";
export const shortSessionURL = process.env.SHORT_SESSION_URL ?? "http://wma-short:8080";

export default defineConfig({
  // Browser journeys (tests/e2e/specs) and accessibility checks (tests/accessibility/specs) share this runner.
  testDir: "..",
  testMatch: ["e2e/specs/**/*.spec.ts", "accessibility/specs/**/*.spec.ts"],
  // One shared database: specs reset it before each test, so they must not run concurrently.
  workers: 1,
  fullyParallel: false,
  forbidOnly: true,
  retries: 0,
  reporter: [["list"], ["html", { open: "never", outputFolder: "playwright-report" }]],
  outputDir: "test-results",
  use: {
    baseURL,
    trace: "retain-on-failure",
  },
  // Every spec runs at both verification widths (R20).
  projects: [
    { name: "desktop-1280", use: { ...devices["Desktop Chrome"], viewport: { width: 1280, height: 800 } } },
    { name: "mobile-375", use: { ...devices["Desktop Chrome"], viewport: { width: 375, height: 812 } } },
  ],
});
