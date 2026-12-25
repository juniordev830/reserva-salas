// Synthetic browser-only session isolation; all API calls are intercepted.
import assert from 'node:assert/strict';
import { chromium } from 'playwright-core';
import { preview } from 'vite';

const server = await preview({ preview: { host: '127.0.0.1', port: 0, strictPort: true } });
const origin = `http://127.0.0.1:${server.httpServer.address().port}`;
const api = 'http://localhost:8080';
const headers = { 'access-control-allow-origin': origin, 'access-control-allow-headers': 'Content-Type, Authorization', 'access-control-allow-methods': 'GET, POST, DELETE, OPTIONS' };
const booking = (id, label) => ({ id, roomId: id, startsAt: '2030-01-05T09:00:00Z', endsAt: '2030-01-05T10:00:00Z', ownerId: label });
const room = (id, name) => ({ id, name, capacity: 4, active: true });
let browser;
try {
  browser = await chromium.launch({ executablePath: process.env.CHROMIUM_PATH || undefined, args: ['--disable-background-networking'] });
  const page = await browser.newPage({ viewport: { width: 390, height: 844 } });
  const pageErrors = [];
  const unexpected = [];
  page.on('pageerror', err => pageErrors.push(err.message));
  let holdAlice = false;
  let releaseAlice;
  let aliceStarted;
  const started = new Promise(resolve => { aliceStarted = resolve; });
  const released = new Promise(resolve => { releaseAlice = resolve; });
  await page.route('**/*', async route => {
    const req = route.request();
    const url = new URL(req.url());
    if (url.origin === origin) return route.continue();
    if (url.origin !== api) { unexpected.push(url.origin); return route.abort(); }
    if (req.method() === 'OPTIONS') return route.fulfill({ status: 204, headers });
    const actor = req.headers().authorization === 'Bearer alice-fictional' ? 'alice' : 'bob';
    if (req.method() === 'GET' && url.pathname === '/api/rooms') {
      return route.fulfill({ headers, json: [room(actor === 'alice' ? 1 : 2, actor === 'alice' ? 'Sala Alice' : 'Sala Beto')] });
    }
    if (req.method() === 'GET' && url.pathname === '/api/bookings') {
      if (holdAlice && actor === 'alice') {
        aliceStarted();
        await released;
        // May already be aborted because the user replaced the access token.
        try { await route.fulfill({ status: 400, headers, body: 'PRIVATE_ALICE_OLD_RESPONSE' }); } catch { /* obsolete request */ }
        return;
      }
      return route.fulfill({ headers, json: [booking(actor === 'alice' ? 1 : 2, actor)] });
    }
    unexpected.push(`${req.method()} ${url.pathname}`);
    return route.abort();
  });
  await page.goto(origin);
  const token = page.getByLabel('Token JWT', { exact: true });
  await token.fill('alice-fictional');
  await page.getByRole('listitem').filter({ hasText: 'Sala Alice' }).waitFor();
  holdAlice = true;
  await page.getByRole('button', { name: 'Atualizar' }).click();
  await started;
  await token.fill('bob-fictional');
  await page.getByRole('listitem').filter({ hasText: 'Sala Beto' }).waitFor();
  releaseAlice();
  // Let the previously held HTTP response settle, then assert no stale data or errors.
  await page.waitForTimeout(250);
  assert.equal(await page.getByRole('alert').count(), 0, 'obsolete response leaked into the new session');
  assert.equal(await page.getByText('PRIVATE_ALICE_OLD_RESPONSE').count(), 0);
  assert.equal(await page.getByRole('listitem').filter({ hasText: 'Sala Alice' }).count(), 0);
  await token.fill('');
  assert.equal(await page.getByRole('listitem').count(), 0);
  assert.equal(await page.getByRole('alert').count(), 0);
  assert.deepEqual(pageErrors, []);
  assert.deepEqual(unexpected, []);
  assert.equal(await page.evaluate(() => document.documentElement.scrollWidth), 390);
  console.log('OK: obsolete session response ignored; token cleared and no browser errors');
} finally {
  await browser?.close();
  await new Promise((resolve, reject) => server.httpServer.close(error => error ? reject(error) : resolve()));
}
