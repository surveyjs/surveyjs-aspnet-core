import { expect, test } from '@playwright/test';
import { expectIds, orders, question, recordRequests, sortedIds } from './records.helpers.js';

const range = (from, to) => Array.from({ length: to - from + 1 }, (_, i) => from + i);

test('one GET loads every order and filtering, sorting, and pagination stay in the browser', async ({ page }) => {
    const requests = recordRequests(page);
    const [loaded] = await Promise.all([
        page.waitForResponse(response => new URL(response.url()).pathname === '/api/orders'),
        page.goto('/examples/records-load'),
    ]);
    expect(await loaded.json()).toEqual(orders);
    await expectIds(page, range(1, 10));
    await expect(question(page).getByRole('button', { name: 'Page 1 of 24' })).toBeVisible();

    await question(page).getByRole('button', { name: 'Next', exact: true }).click();
    await expectIds(page, range(11, 20));

    await question(page).getByRole('button', { name: 'Sort by Amount', exact: true }).click();
    await expectIds(page, sortedIds('amount', 'desc').slice(10, 20));

    await page.locator('.sd-filter__chip', { hasText: 'Country' }).click();
    await page.getByRole('listbox', { name: 'Country' }).getByRole('option', { name: 'Germany', exact: true }).click();
    await page.getByRole('button', { name: 'Apply', exact: true }).click();
    const germany = orders.filter(order => order.country === 'Germany');
    await expectIds(page, sortedIds('amount', 'desc', germany).slice(0, 10));

    expect(requests.map(request => request.call)).toEqual(['GET /api/orders']);
    await page.locator('#panel-tab-stored').click();
    await expect(page.locator('#stored')).toContainText('240 rows');
});

test('the matrix displays records as text without editing controls', async ({ page }) => {
    await page.goto('/examples/records-load');
    await expectIds(page, range(1, 10));
    const matrix = question(page);
    const customer = matrix.locator('tbody tr').first().locator('td[title="Customer"]');
    await expect(customer).toHaveText(orders[0].customer);
    const editors = matrix.locator('tbody :is(input, select, textarea):not(.sd-checkbox--view input[type="checkbox"][tabindex="-1"])');
    await expect(editors).toHaveCount(0);
    await expect(matrix.getByRole('button', { name: /^(Add Row|Remove)$/ })).toHaveCount(0);
});

test('a failed read says what failed, and Retry reads again', async ({ page }) => {
    let fail = true;
    await page.route('**/api/orders', route => fail ? route.fulfill({ status: 503, json: { error: 'Unavailable' } }) : route.fallback());
    await page.goto('/examples/records-load');
    const status = page.locator('[data-show="records-status"]');
    await expect(status).toHaveText("Couldn't load the orders: GET /api/orders answered 503");
    await expectIds(page, []);

    fail = false;
    await page.locator('#retry-load').click();
    await expectIds(page, range(1, 10));
    await expect(status).toBeHidden();
    await expect(page.locator('#retry-load')).toBeHidden();
});
