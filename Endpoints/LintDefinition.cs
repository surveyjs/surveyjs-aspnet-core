using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>Lint JSON Schemas: PUT /api/forms/{id}, linted first. Program.cs maps it in place of CreatorLoadSave.cs when LINT_DEFINITIONS=true.</summary>
public static class LintDefinition
{
    public static IEndpointRouteBuilder MapLintDefinition(this IEndpointRouteBuilder app)
    {
        #region sjs:lint-definition.server
        app.MapPut("/api/forms/{id}", async (string id, HttpRequest request, ClaimsPrincipal user, IAuthorizationService auth, SurveyDb db, SurveyJsService service) =>
        {
            var allowed = await auth.AuthorizeAsync(user, "edit-forms");
            if (!allowed.Succeeded)
                return Results.Json(new { error = allowed.Failure?.FailureReasons.FirstOrDefault()?.Message }, statusCode: 403);
            // Decode the raw body so that empty JSON objects stay objects
            var definition = await StoredJson.ReadBodyAsync(request);

            var lint = await service.PostAsync("/schema", definition, TimeSpan.FromSeconds(10));
            if (lint is { Status: 422, Object: { } found } && found.ContainsKey("errors") && found.ContainsKey("warnings"))
                return Results.Text(lint.Text, "application/json", statusCode: 422);
            // Save when the linter reports a clean result or warnings only
            var warningsOnly = lint is { Status: 200, Object: { Count: 1 } answer } && answer.ContainsKey("warnings");
            if (!warningsOnly && lint is not { Status: 200, Object.Count: 0 })
                throw service.Unexpected("/schema", lint);
            await StoredJson.UpsertAsync(db, StoredTable.Forms, id, definition);

            return warningsOnly ? Results.Json(new { warnings = lint.Object!["warnings"] }) : Results.NoContent();
        });
        #endregion
        return app;
    }
}
