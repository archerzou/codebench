import { expect, test } from '@playwright/test'

// Guide 04/06: the first smoke test is anonymous — open a free problem, press Run, see a result row.
// It crosses every hop: web → API (POST /runs) → outbox → NATS → worker → sandbox container → results.graded →
// API → GET /submissions/{id} polled by the browser.
test('an anonymous visitor runs the starter code of a free problem and sees graded results', async ({ page }) => {
  await page.goto('/')
  await page.getByRole('link', { name: /Sum of Evens/ }).first().click()
  await expect(page).toHaveURL(/\/problems\/sum-of-evens$/)
  await expect(page.locator('.monaco-editor')).toBeVisible({ timeout: 30_000 })

  const results = page.getByRole('region', { name: 'Results' })
  await expect(results).toContainText('Nothing run yet')

  // The desktop toolbar's Run (the sticky mobile bar has its own, hidden at this width).
  await page.getByRole('button', { name: /^Run/ }).first().click()

  // The starter compiles and throws NotImplementedException: a graded Wrong answer with the visible tests only.
  const status = results.getByRole('status')
  await expect(status).toContainText('Wrong answer', { timeout: 90_000 })
  const rows = results.getByRole('list', { name: 'Test results' }).getByRole('listitem')
  await expect(rows.first()).toBeVisible()
  expect(await rows.count()).toBeGreaterThan(0)
  await expect(results).not.toContainText('hidden') // a Run never grades hidden tests
})
