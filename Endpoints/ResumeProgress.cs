using System.Security.Claims;
using Microsoft.EntityFrameworkCore;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>Resume Progress: GET, PUT and DELETE /api/progress/{formId}, one draft per user and form.</summary>
public static class ResumeProgress
{
    public static IEndpointRouteBuilder MapResumeProgress(this IEndpointRouteBuilder app)
    {
        #region sjs:resume-progress.server
        // Return JSON null when the user has no saved progress for this form
        app.MapGet("/api/progress/{formId}", async (string formId, ClaimsPrincipal user, SurveyDb db) =>
        {
            if (user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
                return Results.Json(new { error = "Sign in to load progress" }, statusCode: 401);
            var key = $"{userId}:{formId}";
            var json = await db.Progress.Where(p => p.Key == key).Select(p => p.Json).SingleOrDefaultAsync();

            return Results.Text(json ?? "null", "application/json");
        });

        // Keep a separate draft for each user and form
        app.MapPut("/api/progress/{formId}", async (string formId, HttpRequest request, ClaimsPrincipal user, SurveyDb db) =>
        {
            if (user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
                return Results.Json(new { error = "Sign in to save progress" }, statusCode: 401);
            // Decode the raw body so that empty JSON objects stay objects
            var progress = await StoredJson.ReadBodyAsync(request);
            await StoredJson.UpsertAsync(db, StoredTable.Progress, $"{userId}:{formId}", progress);

            return Results.NoContent();
        });
        #endregion

        #region sjs:resume-progress.delete
        app.MapDelete("/api/progress/{formId}", async (string formId, ClaimsPrincipal user, SurveyDb db) =>
        {
            if (user.FindFirstValue(ClaimTypes.NameIdentifier) is not { } userId)
                return Results.Json(new { error = "Sign in to clear progress" }, statusCode: 401);
            var key = $"{userId}:{formId}";
            await db.Progress.Where(p => p.Key == key).ExecuteDeleteAsync();

            return Results.NoContent();
        });
        #endregion
        return app;
    }
}
