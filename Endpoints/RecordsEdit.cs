using Microsoft.EntityFrameworkCore;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>
/// Add, Edit, and Delete Records: the list reads with GET /api/orders (Endpoints/RecordsLoad.cs) and writes one record at a
/// time here.
/// </summary>
public static class RecordsEdit
{
    public static IEndpointRouteBuilder MapRecordsEdit(this IEndpointRouteBuilder app)
    {
        #region sjs:records-edit.server
        app.MapPost("/api/orders", async (HttpRequest request, SurveyDb db) =>
        {
            var order = new Order { OrderedOn = Orders.Today(), Status = "new" };
            (await Orders.ValuesAsync(request)).ApplyTo(order);
            db.Orders.Add(order);
            await db.SaveChangesAsync();
            // Return the saved order so that the matrix can use its assigned ID
            return Results.Json(order, statusCode: 201);
        });

        app.MapPatch("/api/orders/{id}", async (string id, HttpRequest request, SurveyDb db) =>
        {
            var values = await Orders.ValuesAsync(request, update: true);
            var order = await db.Orders.AsTracking().SingleOrDefaultAsync(o => o.Id == Orders.Key(id))
                ?? throw new ErrorResponseException(404, "Unknown order");
            // Update only the fields sent by the client
            values.ApplyTo(order);
            await db.SaveChangesAsync();
            return Results.NoContent();
        });

        app.MapDelete("/api/orders/{id}", async (string id, SurveyDb db) =>
            await db.Orders.Where(o => o.Id == Orders.Key(id)).ExecuteDeleteAsync() > 0
                ? Results.NoContent() : throw new ErrorResponseException(404, "Unknown order"));
        #endregion
        return app;
    }
}
