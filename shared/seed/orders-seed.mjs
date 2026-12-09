// Writes shared/seed/orders.json: the 240 orders the "Work with Records" examples read and write.
// Deterministic (a fixed seed for a small PRNG), so running it again writes the same file:
//
//   node shared/seed/orders-seed.mjs
//
// The rows are built to exercise the filter and the sort: null countries and statuses, non-ASCII
// and apostrophe customer names, products with "%" and "_" next to look-alikes ("USB_C" / "USB-C",
// "100%" / "1000"), and dates across 2025 and 2026.
import { writeFileSync } from "node:fs";
import { fileURLToPath } from "node:url";

const target = fileURLToPath(new URL("./orders.json", import.meta.url));

// mulberry32: a small, fixed PRNG; Math.random() would change the file on every run
let state = 20261202;
function random() {
  state = (state + 0x6d2b79f5) | 0;
  let t = Math.imul(state ^ (state >>> 15), 1 | state);
  t = (t + Math.imul(t ^ (t >>> 7), 61 | t)) ^ t;
  return ((t ^ (t >>> 14)) >>> 0) / 4294967296;
}
const pick = (list) => list[Math.floor(random() * list.length)];

const customers = [
  "Anna Schmidt", "Ben Carter", "Chloé Dubois", "Daniel Novak", "Elena Rossi", "Felix Wagner",
  "Grace Kim", "Hugo Martin", "Ingrid Larsen", "Jakub Kowalski", "Karin Berg", "Liam O'Brien",
  "Marta García", "Niklas Weiß", "Olivia Brown", "Pablo Núñez", "Quentin Moreau", "Rosa Bianchi",
  "Siobhan O'Neill", "Tomás Ruiz", "Ulrike Hahn", "Victor Lambert", "Wiktoria Wiśniewska", "Xavier Petit",
  "Yasmin Haddad", "Zoë Laurent", "Ágnes Kovács", "Åsa Lindqvist", "Émile Girard", "Øystein Dahl",
];
const countries = ["Germany", "France", "Spain", "Italy", "Poland", "Sweden", "United Kingdom"];
const statuses = ["new", "processing", "shipped", "delivered", "cancelled"];
const products = [
  ["Desk lamp", 39.9], ["Office chair", 249], ["Standing desk", 529], ["Monitor arm", 89.5],
  ["USB_C hub", 45], ["USB-C cable", 12.99], ["Paper 100% recycled", 7.25], ["Paper 1000 sheets", 18.4],
  ["Keyboard", 59], ["Headset", 79.95],
];

function dateText(day) {
  const date = new Date(Date.UTC(2025, 0, 1) + day * 86400000);
  return date.toISOString().slice(0, 10);
}

const orders = [];
for (let id = 1; id <= 240; id++) {
  const [product, price] = pick(products);
  const quantity = 1 + Math.floor(random() * 12);
  orders.push({
    id,
    customer: pick(customers),
    country: random() < 0.04 ? null : pick(countries),
    product,
    quantity,
    amount: Math.round(price * quantity * 100) / 100,
    ordered_on: dateText(Math.floor(random() * 699)),   // 2025-01-01 .. 2026-11-30
    status: random() < 0.04 ? null : pick(statuses),
    priority: random() < 0.25,
  });
}

// One order per line, as the other seed files
const line = (order) => "  { " + Object.entries(order).map(([key, value]) => `${JSON.stringify(key)}: ${JSON.stringify(value)}`).join(", ") + " }";
writeFileSync(target, "[\n" + orders.map(line).join(",\n") + "\n]\n");
console.log(`Wrote ${orders.length} orders to ${target}`);
