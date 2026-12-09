// Filter, Sort, and Paginate on the Server
import { mountSurvey, page } from "./host.js";
import { bindRetry, showDataError } from "./records-demo.js";

// #region sjs:records-query.client
import { Model, toFilterTree } from "survey-core";

async function post(url, body) {
  const response = await fetch(url, { method: "POST", headers: { "Content-Type": "application/json" }, body: JSON.stringify(body) });
  const answer = await response.json().catch(() => null);
  if (!response.ok) throw new Error(answer?.error ?? `POST ${url} answered ${response.status}`);
  return answer;
}

const source = {
  // Delegate pagination, sorting, and filtering to the server
  capabilities: { paging: true, sorting: true, filtering: true },
  // Convert the filter to a JSON tree so that the server can validate its conditions
  read: ({ skip, take, filter, sort }) =>
    post("/api/orders/query", { skip, take, filter: toFilterTree(filter), sort })
      .then(({ records, total }) => ({ records, total })),
  // Supply an optional match count for the Filter control's "Show N items" button
  count: (filter) => post("/api/orders/count", { filter: toFilterTree(filter) }).then(({ total }) => total)
};

const survey = new Model(page.definition);
survey.getQuestionByName("orders").dataSource = source;
// #endregion

survey.onDataSourceError.add((_, options) => showDataError(options));
bindRetry(survey);
mountSurvey(survey);
