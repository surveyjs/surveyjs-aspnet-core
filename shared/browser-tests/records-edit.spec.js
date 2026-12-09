import { expect, test } from '@playwright/test';
import { cell, expectIds, orders, question, recordRequests } from './records.helpers.js';

const range = (from, to) => Array.from({ length: to - from + 1 }, (_, i) => from + i);
const writes = requests => requests.filter(request => !request.call.startsWith('GET '));

/** Every spec starts from the seeded orders and leaves them so: Start over's request, as the page sends it. */
const startOver = request => request.post('/demo/orders/reset', { headers: { 'Sec-Fetch-Site': 'same-origin' } });
test.beforeEach(async ({ request }) => {
    expect((await startOver(request)).status()).toBe(204);
});
test.afterEach(async ({ request }) => {
    await startOver(request);
});

async function edit(page, row, column, value) {
    const input = cell(page, row, column);
    await input.fill(value);
    await input.press('Tab');
}

test('each edit, added row and removed row is one request, and Data shows the changed rows', async ({ page }) => {
    const requests = recordRequests(page);
    await page.goto('/examples/records-edit');
    await expectIds(page, range(1, 10));

    const patched = page.waitForResponse(r => r.url().endsWith('/api/orders/1') && r.request().method() === 'PATCH');
    await edit(page, 1, 'Quantity', '42');
    expect((await patched).status()).toBe(204);
    await page.getByRole('checkbox', { name: 'row 2, column Priority', exact: true }).press('Space');

    const inserted = page.waitForResponse(r => new URL(r.url()).pathname === '/api/orders' && r.request().method() === 'POST');
    await question(page).getByRole('button', { name: 'Add Order', exact: true }).click();
    const stored = await (await inserted).json();
    expect(stored).toMatchObject({ customer: null, status: 'new', priority: false });
    expect(stored.id).toBeGreaterThan(240);   // AUTOINCREMENT: never an id used before, even after Start over
    await expect(question(page).getByRole('button', { name: 'Page 25 of 25' })).toBeVisible();
    await expectIds(page, [stored.id]);

    const removed = page.waitForResponse(r => r.url().endsWith(`/api/orders/${stored.id}`) && r.request().method() === 'DELETE');
    await question(page).getByRole('button', { name: 'Remove', exact: true }).first().click();
    expect((await removed).status()).toBe(204);

    await question(page).getByRole('button', { name: 'First', exact: true }).click();
    const deleted = page.waitForResponse(r => r.url().endsWith('/api/orders/3') && r.request().method() === 'DELETE');
    await question(page).getByRole('button', { name: 'Remove', exact: true }).nth(2).click();
    expect((await deleted).status()).toBe(204);

    await expect.poll(() => writes(requests)).toEqual([
        { call: 'PATCH /api/orders/1', body: { quantity: 42 } },
        { call: 'PATCH /api/orders/2', body: { priority: true } },
        { call: 'POST /api/orders', body: {} },
        { call: `DELETE /api/orders/${stored.id}`, body: undefined },
        { call: 'DELETE /api/orders/3', body: undefined },
    ]);
    expect(requests.filter(request => request.call === 'GET /api/orders')).toHaveLength(1);   // writes don't read again

    await page.locator('#panel-tab-stored').click();
    const data = page.locator('#stored');
    await expect(data).toContainText('239 rows');
    await expect(data).toContainText('"changed": [\n      "quantity"');
    await expect(data).toContainText('"changed": [\n      "priority"');
    await expect(data.locator('[data-field="json"]').nth(3)).toHaveText('[\n  3\n]');   // removed
});

test('a failed write keeps the edit on screen and says what failed', async ({ page }) => {
    await page.goto('/examples/records-edit');
    await expectIds(page, range(1, 10));
    await page.locator('#fail-next-write').check();

    const failed = page.waitForResponse(r => r.url().endsWith('/api/orders/3'));
    await edit(page, 3, 'Quantity', '77');
    expect((await failed).status()).toBe(503);
    await expect(page.locator('[data-show="records-status"]')).toHaveText(
        "Couldn't save your change: The demo failed this write on purpose. Your change stays on screen, but the server doesn't have it.");
    await expect(cell(page, 3, 'Quantity')).toHaveValue('77');
    await expect(page.locator('#fail-next-write')).not.toBeChecked();   // only the next write
    await expect(page.locator('#retry-load')).toBeHidden();

    const stored = await (await page.request.get('/api/orders')).json();
    expect(stored[2]).toEqual(orders[2]);

    const saved = page.waitForResponse(r => r.url().endsWith('/api/orders/3'));
    await edit(page, 3, 'Quantity', '78');
    expect((await saved).status()).toBe(204);
    await expect(page.locator('[data-show="records-status"]')).toBeHidden();
});

test('Start over restores the seeded orders and reads them again', async ({ page }) => {
    await page.goto('/examples/records-edit');
    await expectIds(page, range(1, 10));
    const patched = page.waitForResponse(r => r.url().endsWith('/api/orders/1'));
    await edit(page, 1, 'Customer', 'Changed');
    await patched;

    const read = page.waitForResponse(r => new URL(r.url()).pathname === '/api/orders' && r.request().method() === 'GET');
    await page.locator('#start-over').click();
    await read;
    await expect(cell(page, 1, 'Customer')).toHaveValue(orders[0].customer);
    expect(await (await page.request.get('/api/orders')).json()).toEqual(orders);
});
