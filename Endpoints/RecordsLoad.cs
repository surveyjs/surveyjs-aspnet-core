using Microsoft.EntityFrameworkCore;
using SurveyJsAspNetCore.Data;

namespace SurveyJsAspNetCore.Endpoints;

/// <summary>Load All Records into the Client: GET /api/orders returns every order; the list filters, sorts and pages them.</summary>
public static class RecordsLoad
{
    public static IEndpointRouteBuilder MapRecordsLoad(this IEndpointRouteBuilder app)
    {
        #region sjs:records-load.server
        // Return the full dataset for client-side filtering, sorting, and pagination
        app.MapGet("/api/orders", async (SurveyDb db) => await db.Orders.OrderBy(o => o.Id).ToListAsync());
        #endregion
        return app;
    }
}
