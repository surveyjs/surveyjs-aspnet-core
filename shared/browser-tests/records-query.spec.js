import { expect, test } from '@playwright/test';
import { expectIds, orders, question, recordRequests } from './records.helpers.js';

/** Run an action and return the POST /api/orders/query it sends. */
async function query(page, action) {
    const isQuery = r => new URL(r.url()).pathname === '/api/orders/query';
    const [response] = await Promise.all([page.waitForResponse(isQuery), action()]);
    return { body: response.request().postDataJSON(), answer: await response.json() };
}

test('changing the page, sort order, or filter sends one POST, with the filter as a JSON tree', async ({ page }) => {
    const requests = recordRequests(page);
    const first = await query(page, () => page.goto('/examples/records-query'));
    expect(first.body).toEqual({ skip: 0, take: 10, filter: null, sort: [] });
    expect(first.answer.total).toBe(240);
    expect(first.answer.records).toEqual(orders.slice(0, 10));
    await expectIds(page, orders.slice(0, 10).map(order => order.id));
    const editors = question(page).locator('tbody :is(input, select, textarea):not(.sd-checkbox--view input[type="checkbox"][tabindex="-1"])');
    await expect(editors).toHaveCount(0);

    const next = await query(page, () => question(page).getByRole('button', { name: 'Next', exact: true }).click());
    expect(next.body).toEqual({ skip: 10, take: 10, filter: null, sort: [] });
    await expectIds(page, orders.slice(10, 20).map(order => order.id));

    const sorted = await query(page, () => page.getByRole('button', { name: 'Sort by Customer', exact: true }).click());
    expect(sorted.body).toEqual({ skip: 10, take: 10, filter: null, sort: [{ field: 'customer', direction: 'asc' }] });
    await expectIds(page, sorted.answer.records.map(order => order.id));

    const countries = page.getByRole('listbox', { name: 'Country' });
    await expect(async () => {   // a click while the matrix renders the new page can miss the popup
        if (!await countries.isVisible()) await page.locator('.sd-filter__chip', { hasText: 'Country' }).click();
        await expect(countries).toBeVisible({ timeout: 1000 });
    }).toPass();
    await countries.getByRole('option', { name: 'Germany', exact: true }).click();
    const filtered = await query(page, () => page.getByRole('button', { name: 'Apply', exact: true }).click());
    expect(typeof filtered.body.filter).toBe('object');
    expect(JSON.stringify(filtered.body.filter)).toContain('"field":"country"');
    expect(filtered.body.take).toBe(10);
    const germany = orders.filter(order => order.country === 'Germany');
    expect(filtered.answer.total).toBe(germany.length);
    expect(filtered.answer.records.every(order => order.country === 'Germany')).toBe(true);
    await expectIds(page, filtered.answer.records.map(order => order.id));

    await page.waitForTimeout(500);   // nothing else follows
    expect(requests.map(request => request.call)).toEqual(Array(4).fill('POST /api/orders/query'));   // load, next, sort, filter
});

test("a search for O'Brien reaches the database as a value", async ({ page }) => {
    await query(page, () => page.goto('/examples/records-query'));
    const searched = await query(page, () => page.getByPlaceholder('Search customers and products').fill("O'Brien"));
    expect(searched.body.filter).toEqual({ or: [
        { field: 'customer', op: 'contains', value: "O'Brien" },
        { field: 'product', op: 'contains', value: "O'Brien" },
    ] });
    const obrien = orders.filter(order => order.customer === "Liam O'Brien");
    expect(searched.answer.total).toBe(obrien.length);
    await expectIds(page, obrien.map(order => order.id));
    await expect(page.locator('[data-show="records-status"]')).toBeHidden();
});

test('All Filters asks the server how many orders match', async ({ page }) => {
    await query(page, () => page.goto('/examples/records-query'));
    const [response] = await Promise.all([
        page.waitForResponse(r => new URL(r.url()).pathname === '/api/orders/count'),
        page.getByRole('button', { name: 'All Filters', exact: true }).click(),
    ]);
    expect(response.request().postDataJSON()).toEqual({ filter: null });
    expect(await response.json()).toEqual({ total: 240 });
});

test('a failed query says what failed, and Retry reads again', async ({ page }) => {
    let fail = true;
    await page.route('**/api/orders/query', route => fail ? route.fulfill({ status: 400, json: { error: 'The filter is not valid' } }) : route.fallback());
    await page.goto('/examples/records-query');
    await expect(page.locator('[data-show="records-status"]')).toHaveText("Couldn't load the orders: The filter is not valid");
    fail = false;
    await query(page, () => page.locator('#retry-load').click());
    await expectIds(page, orders.slice(0, 10).map(order => order.id));
    await expect(page.locator('[data-show="records-status"]')).toBeHidden();
});
