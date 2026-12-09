using SurveyJsAspNetCore.Data;
using SurveyJsAspNetCore.Integration;

namespace SurveyJsAspNetCore.Demo;

/// <summary>
/// Demo only: the two controls records-edit adds around its list. Delete this file (and its lines in Program.cs) when
/// you copy an example into your app.
/// </summary>
public static class DemoOrders
{
    /// <summary>
    /// "Fail the next write" sends its next write with X-Demo-Fail, and this answers it with 503 before it reaches the
    /// endpoint, so the page can show what a failed write does. Nothing is written. Reads, POST /api/orders/query and
    /// /count included, are never failed.
    /// </summary>
    public static IApplicationBuilder UseDemoFailWrite(this IApplicationBuilder app) => app.Use(async (context, next) =>
    {
        var request = context.Request;
        var write = request.Method switch
        {
            "POST" => request.Path.Equals("/api/orders"),
            "PATCH" or "DELETE" => request.Path.StartsWithSegments("/api/orders", out var rest)
                && rest.Value!.Length > 1 && rest.Value.IndexOf('/', 1) < 0,
            _ => false,
        };
        if (write && request.Headers.ContainsKey("X-Demo-Fail"))
        {
            await ApiErrors.WriteAsync(context, StatusCodes.Status503ServiceUnavailable, "The demo failed this write on purpose");
            return;
        }
        await next(context);
    });

    /// <summary>
    /// POST /demo/orders/reset, records-edit's Start over: the seeded orders again (in demo mode, in the visitor's
    /// sandbox). Same-origin only: the page's fetch sends Sec-Fetch-Site: same-origin, a cross-site form post doesn't.
    /// </summary>
    public static IEndpointRouteBuilder MapDemoOrders(this IEndpointRouteBuilder app)
    {
        app.MapPost("/demo/orders/reset", async (HttpRequest request, SurveyDb db) =>
        {
            if (request.Headers["Sec-Fetch-Site"] != "same-origin")
            {
                throw new ErrorResponseException(StatusCodes.Status403Forbidden, "Start over works from this site's page only");
            }
            await SurveyDbSetup.Seeder().SeedOrdersAsync(db);
            return Results.NoContent();
        });
        return app;
    }
}
