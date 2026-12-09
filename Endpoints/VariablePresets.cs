using System.Security.Claims;
using Microsoft.AspNetCore.Authorization;
using Microsoft.EntityFrameworkCore;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>Variable Presets: GET and PUT /api/variable-presets/{formId}, the Preview tab's preset list.</summary>
public static class VariablePresets
{
    public static IEndpointRouteBuilder MapVariablePresets(this IEndpointRouteBuilder app)
    {
        #region sjs:variable-presets.server
        app.MapGet("/api/variable-presets/{formId}", async (string formId, SurveyDb db) =>
        {
            var json = await db.VariablePresets.Where(p => p.Key == formId).Select(p => p.Json).SingleOrDefaultAsync();
            return Results.Text(json ?? "[]", "application/json");
        });

        app.MapPut("/api/variable-presets/{formId}", async (string formId, HttpRequest request, ClaimsPrincipal user, IAuthorizationService auth, SurveyDb db) =>
        {
            var allowed = await auth.AuthorizeAsync(user, "edit-forms");
            if (!allowed.Succeeded)
                return Results.Json(new { error = allowed.Failure?.FailureReasons.FirstOrDefault()?.Message }, statusCode: 403);
            // Decode the raw body so that empty JSON objects stay objects
            var presets = await StoredJson.ReadBodyAsync(request);
            await StoredJson.UpsertAsync(db, StoredTable.VariablePresets, formId, presets);

            return Results.NoContent();
        });
        #endregion
        return app;
    }
}
