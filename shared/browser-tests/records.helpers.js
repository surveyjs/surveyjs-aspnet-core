// Shared by the Work with Records specs: the seeded orders, the records a page shows and the requests it sends.
import { expect } from '@playwright/test';
import { sharedJson } from './helpers.js';

export const orders = sharedJson('seed/orders.json');

/** The Dynamic Matrix question named "orders". */
export const question = page => page.locator('[data-name="orders"]');

/** The ids in the Order column of the page the matrix shows, top to bottom. */
export function shownIds(page) {
    return question(page).locator('tbody td:is([title="Order"], [title="Order #"])').evaluateAll(cells =>
        cells.map(cell => Number(cell.querySelector('input')?.value ?? cell.textContent)));
}

/** Wait until the matrix shows these ids. */
export async function expectIds(page, ids) {
    await expect.poll(() => shownIds(page), { timeout: 10_000 }).toEqual(ids);
}

/** A cell's editor: row counts from 1 on the page the matrix shows. */
export function cell(page, row, column) {
    return page.getByLabel(`row ${row}, column ${column}`, { exact: true });
}

/** Every request the page sends to /api/orders…, as "METHOD /path" and its JSON body. */
export function recordRequests(page) {
    const requests = [];
    page.on('request', request => {
        const { pathname } = new URL(request.url());
        if (pathname.startsWith('/api/orders')) {
            requests.push({ call: `${request.method()} ${pathname}`, body: request.postData() ? JSON.parse(request.postData()) : undefined });
        }
    });
    return requests;
}

/** The ids in sort order, with empty values last in either direction. */
export function sortedIds(field, direction, rows = orders) {
    const empty = value => value === null || value === undefined || value === '';
    const compare = (a, b) => typeof a === 'string' ? a.localeCompare(b) : (a > b) - (a < b);
    return [...rows].sort((a, b) => {
        if (empty(a[field]) !== empty(b[field])) return empty(a[field]) ? 1 : -1;
        if (empty(a[field])) return a.id - b.id;
        return compare(a[field], b[field]) * (direction === 'desc' ? -1 : 1) || a.id - b.id;
    }).map(order => order.id);
}
