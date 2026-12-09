using Microsoft.EntityFrameworkCore;
using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>Filter, Sort, and Paginate on the Server: POST /api/orders/query returns one page of the filtered, sorted orders.</summary>
public static class RecordsQuery
{
    public static IEndpointRouteBuilder MapRecordsQuery(this IEndpointRouteBuilder app)
    {
        #region sjs:records-query.server
        // Map allowed filter and sort fields to database columns and types
        var orderFields = new Dictionary<string, QueryField>
        {
            ["id"] = QueryField.Number<Order>(o => o.Id), ["customer"] = QueryField.Text<Order>(o => o.Customer),
            ["country"] = QueryField.Text<Order>(o => o.Country), ["product"] = QueryField.Text<Order>(o => o.Product),
            ["quantity"] = QueryField.Number<Order>(o => o.Quantity), ["amount"] = QueryField.Number<Order>(o => o.Amount),
            ["ordered_on"] = QueryField.Date<Order>(o => o.OrderedOn), ["status"] = QueryField.Text<Order>(o => o.Status),
            ["priority"] = QueryField.Boolean<Order>(o => o.Priority),
        };

        // Accept the filter tree in the POST body for a read-only query
        app.MapPost("/api/orders/query", async (HttpRequest request, SurveyDb db) =>
        {
            // Use the order ID to break ties so that the order stays consistent across pages
            var read = await ReadRequest.FromAsync(request, orderFields, key: "id");
            var orders = FilterTree.Apply(db.Orders, read.Filter, orderFields);
            // Count all matching orders before taking a page
            var total = await orders.CountAsync();
            var records = await FilterTree.OrderBy(orders, read.Sort).Skip(read.Skip).Take(read.Take).ToListAsync();

            return Results.Json(new { records, total });
        });
        #endregion

        // POST /api/orders/count, { filter } → { total }: the Filter Control's "Show N items", without reading the records
        app.MapPost("/api/orders/count", async (HttpRequest request, SurveyDb db) =>
        {
            var filter = await ReadRequest.FilterFromAsync(request);
            return Results.Json(new { total = await FilterTree.Apply(db.Orders, filter, orderFields).CountAsync() });
        });
        return app;
    }
}
