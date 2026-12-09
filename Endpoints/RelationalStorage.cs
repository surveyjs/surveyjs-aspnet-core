using System.Text.Json.Nodes;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>Use Relational Storage: POST /api/claims stores the original JSON, then copies answers into columns.</summary>
public static class RelationalStorage
{
    public static IEndpointRouteBuilder MapRelationalStorage(this IEndpointRouteBuilder app)
    {
        #region sjs:relational-storage.server
        app.MapPost("/api/claims", async (HttpRequest request, SurveyDb db) =>
        {
            // Decode the raw body so that empty JSON objects stay objects
            if (await StoredJson.ReadBodyAsync(request) is not JsonObject body
                || body["data"] is not JsonNode data || body["definitionVersion"] is not JsonValue version)
            {
                return Results.Json(new { error = "Expected { data, definitionVersion }" }, statusCode: 400);
            }

            // Save the full response and its queryable columns in one transaction
            await using var transaction = await db.Database.BeginTransactionAsync();
            var responseId = await StoredJson.InsertResponseAsync(db, "claim", data,
                definitionVersion: version.ToString());
            db.Claims.Add(new StoredClaim
            {
                ResponseId = responseId,
                CustomerEmail = (string?)data["customer_email"],
                Amount = (decimal?)data["amount"],
            });
            await db.SaveChangesAsync();
            await transaction.CommitAsync();

            return Results.Json(new { id = responseId }, statusCode: 201);
        });
        #endregion
        return app;
    }
}
