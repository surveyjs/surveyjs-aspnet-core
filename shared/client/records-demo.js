// Demo only: what the Work with Records pages show around the records. When a read or a write fails, the survey
// keeps the records it shows and does nothing else (survey.onDataSourceError): the page says what failed in
// [data-show="records-status"], and a failed read offers Retry (#retry-load), which reads the source again.
import { note, onRequest, show } from "./host.js";

const WHAT = { read: "load the orders", insert: "add the order", update: "save your change", remove: "delete the order" };

/** Say what failed, in plain words. */
export function showDataError({ operation, error }) {
  const message = `Couldn't ${WHAT[operation] ?? operation}: ${error?.message ?? error}`;
  const kept = operation === "read" ? "" : " Your change stays on screen, but the server doesn't have it.";
  show("records-status", kept ? message.replace(/[.!?]?$/, ".") + kept : message);
  note(message, "error");
  const retry = document.getElementById("retry-load");
  if (retry && operation === "read") retry.hidden = false;
}

/** Read the source again in every question that shows it, each with its own page, filter and sort. */
export function refreshAll(survey) {
  return Promise.all(survey.getAllQuestions().filter((question) => question.dataSource).map((question) => question.refreshDataSource()));
}

/** Retry reads the source again. */
export function bindRetry(survey) {
  document.getElementById("retry-load")?.addEventListener("click", (event) => {
    event.currentTarget.hidden = true;
    show("records-status", "");
    refreshAll(survey);
  });
}

// The next request of the page that succeeds clears the message
onRequest(({ url, status }) => {
  if (url.startsWith("/api/orders") && status >= 200 && status < 300) show("records-status", "");
});
