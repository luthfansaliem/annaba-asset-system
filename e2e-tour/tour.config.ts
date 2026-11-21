import { defineConfig, devices } from "@playwright/test";

/**
 * Role tour against the running demo (scripts/demo-local.sh, or the api-demo + ui-demo-prod launch configs): signs in as each demo role,
 * walks that role's processes for vehicles, stock and fuel, and keeps a video of every role plus a screenshot of every screen in .demo/tour/.
 * It changes demo data (receipts, hand-outs, fills), so run it on the demo database only.
 *
 *   npx playwright test -c e2e-tour/tour.config.ts
 */
export default defineConfig({
  testDir: ".",
  testMatch: /.*\.tour\.ts/,
  workers: 1,
  timeout: 180_000,
  expect: { timeout: 10_000 },
  outputDir: "../.demo/tour/videos",
  reporter: [["list"]],
  use: {
    ...devices["Desktop Chrome"],
    baseURL: process.env.TOUR_BASE_URL ?? "http://localhost:3000",
    viewport: { width: 1440, height: 900 },
    video: { mode: "on", size: { width: 1440, height: 900 } },
    locale: "id-ID", timezoneId: "Asia/Jakarta",
  },
});
