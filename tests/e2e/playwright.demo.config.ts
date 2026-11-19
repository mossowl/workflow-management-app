import { defineConfig, devices } from "@playwright/test";
import base from "./playwright.config";

// The recorded demo (U17): the browser journey at desktop width with video on. Run with
//   docker compose --profile e2e run --rm e2e npx playwright test --config playwright.demo.config.ts
// Videos land in demo-results/ (the journey's two users in demo-results/videos/); docs/results/demo.md links the
// copies kept in the repo. Workers inherit this variable, which journey.spec.ts reads through newContext().
process.env.DEMO_VIDEO_DIR = "demo-results/videos";

export default defineConfig({
  ...base,
  testMatch: ["e2e/specs/journey.spec.ts"],
  grep: /create, assign, comment, progress, resolve/,
  outputDir: "demo-results",
  reporter: [["list"]],
  // slowMo paces the actions so the recording can be followed; it does not change what the journey checks.
  use: { ...base.use, video: { mode: "on", size: { width: 1280, height: 800 } }, launchOptions: { slowMo: 400 } },
  projects: [{ name: "desktop-1280", use: { ...devices["Desktop Chrome"], viewport: { width: 1280, height: 800 } } }],
});
