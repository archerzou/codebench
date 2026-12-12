import { defineConfig, devices } from '@playwright/test'

// Smoke tests against a running Compose stack (build plan 3.4). Nothing is started from here: e2e.yml (or you,
// locally) brings the stack up first. Chromium resolves *.localhost to loopback, so no hosts file is needed.
export default defineConfig({
  testDir: './tests',
  timeout: 120_000, // a Run is queued, picked up by the worker and graded in a fresh sandbox container
  expect: { timeout: 15_000 },
  fullyParallel: false,
  workers: 1,
  forbidOnly: !!process.env.CI,
  retries: process.env.CI ? 1 : 0,
  reporter: [['list'], ['html', { open: 'never', outputFolder: 'playwright-report' }]],
  outputDir: 'test-results',
  use: {
    baseURL: process.env.E2E_APP_URL ?? 'http://app.codebench.localhost',
    trace: 'retain-on-failure',
    screenshot: 'only-on-failure',
    video: 'retain-on-failure',
  },
  projects: [{ name: 'chromium', use: { ...devices['Desktop Chrome'], viewport: { width: 1440, height: 900 } } }],
})
