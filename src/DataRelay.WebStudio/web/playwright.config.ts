import { defineConfig, devices } from "@playwright/test";

// The page in two real browsers, against the real studio started on a fresh
// installation (e2e/start-studio.mjs). The tests share that installation,
// so they run in order: the first account is created once, then used.
export default defineConfig({
  testDir: "e2e",
  fullyParallel: false,
  workers: 1,
  forbidOnly: true,
  retries: 0,
  // The whole check runs beside these tests, and on a computer with few cores
  // a test right in every step ran out of Playwright's 30 s, and a sign-in,
  // whose password is hashed with 600 000 iterations, slow on purpose, of the
  // 5 s an expectation waits. What is waited for stays the same: a page that
  // never shows it still fails.
  timeout: 90_000,
  expect: { timeout: 15_000 },
  reporter: [["list"]],
  use: {
    baseURL: "http://localhost:5100",
    locale: "en-US",
    trace: "retain-on-failure",
  },
  // The first account can be created only once per installation, so one
  // browser creates it and both then sign in with it.
  projects: [
    { name: "first-account", testMatch: "first-account.spec.ts", use: { ...devices["Desktop Chrome"] } },
    { name: "chromium", testIgnore: "first-account.spec.ts", dependencies: ["first-account"], use: { ...devices["Desktop Chrome"] } },
    { name: "firefox", testIgnore: "first-account.spec.ts", dependencies: ["first-account"], use: { ...devices["Desktop Firefox"] } },
  ],
  webServer: {
    command: "node e2e/start-studio.mjs",
    url: "http://localhost:5100/api/access",
    // A studio already listening would be one with other accounts and
    // stations; the tests would pass or fail for reasons not their own.
    reuseExistingServer: false,
    timeout: 60_000,
  },
});
