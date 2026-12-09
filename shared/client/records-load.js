// Load All Records into the Client
import { mountSurvey, page } from "./host.js";
import { bindRetry, showDataError } from "./records-demo.js";

// #region sjs:records-load.client
import { Model } from "survey-core";

// Load all orders in one request so that the matrix can filter, sort, and paginate them in the browser
const source = {
  read: () => fetch("/api/orders").then((response) => {
    if (!response.ok) throw new Error(`GET /api/orders answered ${response.status}`);
    return response.json();
  })
};

const survey = new Model(page.definition);
survey.getQuestionByName("orders").dataSource = source;
// #endregion

survey.onDataSourceError.add((_, options) => showDataError(options));
bindRetry(survey);
mountSurvey(survey);
