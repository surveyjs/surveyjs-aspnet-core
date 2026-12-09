// Add, Edit, and Delete Records
import { mountSurvey, page, show } from "./host.js";
import { bindRetry, refreshAll, showDataError } from "./records-demo.js";

// #region sjs:records-edit.client
import { Model } from "survey-core";

async function send(method, url, body) {
  const init = { method, headers: { "Content-Type": "application/json" }, body: body && JSON.stringify(body) };
  const response = await fetch(url, init);
  const answer = response.status === 204 ? null : await response.json().catch(() => null);
  if (!response.ok) throw new Error(answer?.error ?? `${method} ${url} answered ${response.status}`);
  return answer;
}

const source = {
  read: () => send("GET", "/api/orders"),
  // Use the order ID to identify records when updating or deleting them
  keyField: "id",
  insert: (record) => send("POST", "/api/orders", record),
  // Send only changed fields and use null for cleared values
  update: (id, record, changedFields) =>
    send("PATCH", `/api/orders/${id}`, Object.fromEntries(changedFields.map((field) => [field, record[field] ?? null]))),
  remove: (id) => send("DELETE", `/api/orders/${id}`)
};

const survey = new Model(page.definition);
survey.getQuestionByName("orders").dataSource = source;
survey.onDataSourceError.add((_, options) => showDataError(options));
// #endregion

bindRetry(survey);
mountSurvey(survey);

// Demo only: "Fail the next write" sends the next POST, PATCH or DELETE with X-Demo-Fail, which the demo server
// answers with 503 (App\Http\Middleware\DemoFailWrite). The source above doesn't change.
const failNextWrite = document.getElementById("fail-next-write");
const fetchAndLog = window.fetch;
window.fetch = (input, init = {}) => {
  if (failNextWrite?.checked && ["POST", "PATCH", "DELETE"].includes(init.method) && String(input).startsWith("/api/orders")) {
    failNextWrite.checked = false;
    init = { ...init, headers: { ...init.headers, "X-Demo-Fail": "1" } };
  }
  return fetchAndLog(input, init);
};

// Demo only: Start over puts the seeded orders back on the server, then reads them again
const startOver = document.getElementById("start-over");
startOver?.addEventListener("click", async () => {
  startOver.disabled = true;
  try {
    const response = await fetch("/demo/orders/reset", { method: "POST" });
    if (!response.ok) throw new Error(`the server answered ${response.status}`);
    show("records-status", "");
    await refreshAll(survey);
  } catch (error) {
    show("records-status", `Couldn't start over: ${error.message}. Press Start over to try again.`);
  } finally {
    startOver.disabled = false;
  }
});
