using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>
/// Load and Save Form JSON Schemas: PUT /api/forms/{id}. GET /api/forms/{id} is in LoadDefinitionVariablesData.cs:
/// Creator reads its .definition. This file holds only the PUT, so LINT_DEFINITIONS=true can swap in LintDefinition.cs.
/// </summary>
public static class CreatorLoadSave
{
    public static IEndpointRouteBuilder MapCreatorLoadSave(this IEndpointRouteBuilder app)
    {
        #region sjs:creator-load-save.server
        app.MapPut("/api/forms/{id}", async (string id, HttpRequest request, ClaimsPrincipal user, IAuthorizationService auth, SurveyDb db) =>
        {
            var allowed = await auth.AuthorizeAsync(user, "edit-forms");
            if (!allowed.Succeeded)
                return Results.Json(new { error = allowed.Failure?.FailureReasons.FirstOrDefault()?.Message }, statusCode: 403);
            // Decode the raw body so that empty JSON objects stay objects
            var definition = await StoredJson.ReadBodyAsync(request);
            await StoredJson.UpsertAsync(db, StoredTable.Forms, id, definition);

            return Results.NoContent();
        });
        #endregion
        return app;
    }
}
