using System.Net;
using System.Text.Json.Nodes;
using Microsoft.Extensions.DependencyInjection;
using SurveyJsAspNetCore.Demo;
using SurveyJsAspNetCore.Integration;
using static SurveyJsAspNetCore.Tests.Http;
using static SurveyJsAspNetCore.Tests.OrdersApi;

namespace SurveyJsAspNetCore.Tests;

/// <summary>
/// Work with Records: GET /api/orders, POST /api/orders/query and /count, the writes of records-edit, and the demo's
/// X-Demo-Fail and Start over. Each test starts the app on a freshly seeded database of its own.
/// </summary>
public sealed class RecordsTests : IAsyncLifetime
{
    private const string Read = """{"skip":0,"take":10,"filter":null,"sort":[]}""";
    private const string Shape = "Expected { skip, take, filter, sort }";
    private const string Range = "skip must be 0 or more and take 1 to 100";
    private const string Invalid = "The filter is not valid";

    private readonly TestApp app = new();

    public ValueTask InitializeAsync() => ValueTask.CompletedTask;

    public ValueTask DisposeAsync() => app.DisposeAsync();

    // ---- records-load

    [Fact]
    public async Task GetReturnsEveryOrderInKeyOrderAsSeeded()
    {
        var orders = await OrdersAsync(app);
        Assert.Equal(240, orders.Count);
        AssertJson(Seeded, orders);   // the same values and types: priority is true or false, amount a number
    }

    // ---- records-query

    [Fact]
    public async Task AQueryReturnsOnePageAndTheTotal()
    {
        var page = await (await QueryAsync("""{"skip":10,"take":10,"filter":null,"sort":[]}""")).JsonAsync();
        Assert.Equal(240, (int)page!["total"]!);
        Assert.Equal(Enumerable.Range(11, 10).Select(i => (long)i), Ids(page["records"]));
        AssertJson(Seeded[10], page["records"]![0]);
    }

    [Fact]
    public async Task AQueryFiltersWithATreeAndSortsWithTheKeyLast()
    {
        var page = await (await QueryAsync("""
            {"skip":0,"take":100,"sort":[{"field":"amount","direction":"desc"}],
             "filter":{"and":[{"field":"country","op":"equal","value":"germany"},{"field":"priority","op":"equal","value":true}]}}
            """)).JsonAsync();
        var expected = Seeded.Where(o => (string?)o!["country"] == "Germany" && (bool)o["priority"]!)
            .OrderByDescending(o => (double)o!["amount"]!).ThenBy(o => (long)o!["id"]!).Select(o => (long)o!["id"]!).ToList();
        Assert.NotEmpty(expected);
        Assert.Equal(expected, Ids(page!["records"]));
        Assert.Equal(expected.Count, (int)page["total"]!);
    }

    [Fact]
    public async Task AQuoteInAValueIsAValue()
    {
        var page = await (await QueryAsync("""{"skip":0,"take":100,"filter":{"field":"customer","op":"contains","value":"O'Brien"},"sort":[]}""")).JsonAsync();
        var expected = Seeded.Count(o => (string?)o!["customer"] == "Liam O'Brien");
        Assert.True(expected > 0);
        Assert.Equal(expected, (int)page!["total"]!);
        Assert.Equal(["Liam O'Brien"], page["records"]!.AsArray().Select(o => (string?)o!["customer"]).Distinct());
    }

    [Theory]
    [InlineData("asc")]
    [InlineData("desc")]
    public async Task EmptyValuesSortLastInBothDirections(string direction)
    {
        var page = await (await QueryAsync($$"""{"skip":200,"take":100,"filter":null,"sort":[{"field":"status","direction":"{{direction}}"}]}""")).JsonAsync();
        Assert.Null(page!["records"]!.AsArray()[^1]!["status"]);
    }

    [Fact]
    public async Task TextSortsByItsLowerCase()
    {
        app.Sql("UPDATE orders SET customer = 'aaron Lower' WHERE id = 1");
        var page = await (await QueryAsync("""{"skip":0,"take":1,"filter":null,"sort":[{"field":"customer"}]}""")).JsonAsync();
        Assert.Equal("aaron Lower", (string?)page!["records"]![0]!["customer"]);
    }

    [Fact]
    public async Task CountReturnsTheTotalAFilterMatches()
    {
        var empty = await app.As().PostJsonAsync("/api/orders/count", """{"filter":{"field":"status","op":"empty"}}""");
        Assert.Equal(HttpStatusCode.OK, empty.StatusCode);
        Assert.Equal(Seeded.Count(o => o!["status"] is null), (int)(await empty.JsonAsync())!["total"]!);
        Assert.Equal(240, (int)(await (await app.As().PostJsonAsync("/api/orders/count", """{"filter":null}""")).JsonAsync())!["total"]!);
    }

    public static TheoryData<string, string, string> BadReads => new()
    {
        { "not an object", "[1,2]", Shape },
        { "text that isn't JSON", "skip=0", Shape },
        { "a missing key", """{"skip":0,"take":10,"filter":null}""", Shape },
        { "an extra key", """{"skip":0,"take":10,"filter":null,"sort":[],"search":"x"}""", Shape },
        { "sort is not a list", """{"skip":0,"take":10,"filter":null,"sort":"amount"}""", Shape },
        { "a sort item without a field", """{"skip":0,"take":10,"filter":null,"sort":[{"direction":"asc"}]}""", Shape },
        { "a sort direction", """{"skip":0,"take":10,"filter":null,"sort":[{"field":"amount","direction":"up"}]}""", Shape },
        { "skip below 0", """{"skip":-1,"take":10,"filter":null,"sort":[]}""", Range },
        { "take 0", """{"skip":0,"take":0,"filter":null,"sort":[]}""", Range },
        { "take over 100", """{"skip":0,"take":101,"filter":null,"sort":[]}""", Range },
        { "take as text", """{"skip":0,"take":"10","filter":null,"sort":[]}""", Range },
        { "take as a fraction", """{"skip":0,"take":10.5,"filter":null,"sort":[]}""", Range },
        { "an unknown operator", """{"skip":0,"take":10,"filter":{"field":"amount","op":"like","value":1},"sort":[]}""", Invalid },
        { "expression text", """{"skip":0,"take":10,"filter":"{amount} > 1","sort":[]}""", Invalid },
        { "a value of the wrong type", """{"skip":0,"take":10,"filter":{"field":"amount","op":"greater","value":"a lot"},"sort":[]}""", Invalid },
        { "a date that isn't one", """{"skip":0,"take":10,"filter":{"field":"ordered_on","op":"greater","value":"nope"},"sort":[]}""", Invalid },
        { "an unknown filter field", """{"skip":0,"take":10,"filter":{"field":"secret","op":"equal","value":1},"sort":[]}""", "Unknown field: secret" },
        { "an unknown sort field", """{"skip":0,"take":10,"filter":null,"sort":[{"field":"secret"}]}""", "Unknown field: secret" },
    };

    [Theory]
    [MemberData(nameof(BadReads))]
    public async Task AQueryRefusesABodyItDoesntExpect(string what, string body, string error)
    {
        Assert.True(await (await QueryAsync(body)).ErrorAsync(HttpStatusCode.BadRequest) == error, what);
    }

    [Fact]
    public async Task CountRefusesABodyItDoesntExpect()
    {
        async Task<string?> Count(string body) => await (await app.As().PostJsonAsync("/api/orders/count", body)).ErrorAsync(HttpStatusCode.BadRequest);
        Assert.Equal("Expected { filter }", await Count(Read));
        Assert.Equal("Unknown field: secret", await Count("""{"filter":{"field":"secret","op":"empty"}}"""));
        Assert.Equal(Invalid, await Count("""{"filter":{"nope":[]}}"""));
        Assert.Equal(Invalid, await Count("""{"filter":"{status} empty"}"""));
    }

    [Fact]
    public async Task TheTreeIsCheckedAndCoercedBeforeItReachesSql()
    {
        async Task<string?> Error(string filter) =>
            await (await QueryAsync($$"""{"skip":0,"take":10,"filter":{{filter}},"sort":[]}""")).ErrorAsync(HttpStatusCode.BadRequest);
        Assert.Equal(Invalid, await Error("""{"field":"id","op":"equal","value":"seven"}"""));
        Assert.Equal(Invalid, await Error("""{"field":"priority","op":"equal","value":"maybe"}"""));
        Assert.Equal(Invalid, await Error("""{"and":[]}"""));
        Assert.Equal(Invalid, await Error("""{"or":[{"field":"status","op":"empty"}]}"""));
        Assert.Equal(Invalid, await Error("[]"));
        Assert.Equal("Unknown field: nope", await Error("""{"or":[{"field":"status","op":"empty"},{"not":{"field":"nope","op":"empty"}}]}"""));

        // "10" is 10 for a number field, and "TRUE" true for a boolean one
        var text = await (await QueryAsync("""{"skip":0,"take":10,"filter":{"field":"quantity","op":"equal","value":" 10 "},"sort":[]}""")).JsonAsync();
        Assert.Equal(Seeded.Count(o => (long?)o!["quantity"] == 10), (int)text!["total"]!);
        var flag = await (await QueryAsync("""{"skip":0,"take":10,"filter":{"field":"priority","op":"equal","value":"TRUE"},"sort":[]}""")).JsonAsync();
        Assert.Equal(Seeded.Count(o => (bool)o!["priority"]!), (int)flag!["total"]!);
    }

    [Fact]
    public async Task ContainsTakesPercentAndUnderscoreLiterally()
    {
        var percent = await (await QueryAsync("""{"skip":0,"take":100,"filter":{"field":"product","op":"contains","value":"100%"},"sort":[]}""")).JsonAsync();
        Assert.Equal(Seeded.Count(o => ((string?)o!["product"] ?? "").Contains("100%")), (int)percent!["total"]!);
        Assert.True((int)percent["total"]! > 0);
        var underscore = await (await QueryAsync("""{"skip":0,"take":100,"filter":{"field":"product","op":"contains","value":"b_c"},"sort":[]}""")).JsonAsync();
        Assert.Equal(Seeded.Count(o => ((string?)o!["product"] ?? "").Contains("b_c", StringComparison.OrdinalIgnoreCase)), (int)underscore!["total"]!);
    }

    /// <summary>
    /// contains reads a number or a boolean as its text, as the list does: a whole number as "11", and a boolean as
    /// "true" or "false" (EF Core's bool.ToString(), lowered; SQL's CAST would give "1").
    /// </summary>
    [Fact]
    public async Task ContainsReadsANumberOrABooleanAsItsText()
    {
        async Task<int> Total(string field, string value) =>
            (int)(await (await QueryAsync($$"""{"skip":0,"take":1,"filter":{"field":"{{field}}","op":"contains","value":"{{value}}"},"sort":[]}""")).JsonAsync())!["total"]!;
        var withOne = Seeded.Count(o => o!["quantity"] is not null && ((long)o["quantity"]!).ToString(System.Globalization.CultureInfo.InvariantCulture).Contains('1'));
        Assert.True(withOne > 0);
        Assert.Equal(withOne, await Total("quantity", "1"));
        Assert.Equal(Seeded.Count(o => (bool)o!["priority"]!), await Total("priority", "tru"));
        Assert.Equal(Seeded.Count(o => !(bool)o!["priority"]!), await Total("priority", "FALSE"));
    }

    // ---- records-edit

    [Fact]
    public async Task InsertThenUpdateTheDatabaseAssignsTheIdAndTheDefaultsFillTheRest()
    {
        var insert = await app.As().PostJsonAsync("/api/orders", """{"id":7,"customer":"Zoë Laurent","amount":12.5}""");
        Assert.Equal(HttpStatusCode.Created, insert.StatusCode);
        var order = await insert.JsonAsync();
        AssertJson(JsonNode.Parse($$"""
            {"id":241,"customer":"Zoë Laurent","country":null,"product":null,"quantity":null,"amount":12.5,
             "ordered_on":"{{Orders.Today()}}","status":"new","priority":false}
            """), order);   // the id in the body is ignored

        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Patch, "/api/orders/241", """{"quantity":3,"priority":true}""")).StatusCode);
        var orders = await OrdersAsync(app);
        order!["quantity"] = 3;
        order["priority"] = true;
        AssertJson(order, orders.Single(o => (long)o!["id"]! == 241));
        AssertJson(Seeded[6], orders.Single(o => (long)o!["id"]! == 7));   // order 7 didn't change
    }

    [Fact]
    public async Task AnEmptyObjectInsertsAnOrderOfDefaultsAndANullPriorityIsFalse()
    {
        var empty = await (await app.As().PostJsonAsync("/api/orders", "{}")).JsonAsync();
        Assert.Equal("new", (string?)empty!["status"]);
        Assert.False((bool)empty["priority"]!);
        var nullPriority = await (await app.As().PostJsonAsync("/api/orders", """{"priority":null}""")).JsonAsync();
        Assert.False((bool)nullPriority!["priority"]!);
    }

    [Fact]
    public async Task AnUpdateChangesOnlyTheFieldsItReceives()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Patch, "/api/orders/1", """{"status":null}""")).StatusCode);
        var expected = Seeded[0]!.DeepClone();
        expected["status"] = null;
        AssertJson(expected, (await OrdersAsync(app))[0]);
    }

    [Fact]
    public async Task DeleteRemovesOneOrder()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, "/api/orders/5")).StatusCode);
        var orders = await OrdersAsync(app);
        Assert.Equal(239, orders.Count);
        Assert.DoesNotContain(orders, o => (long)o!["id"]! == 5);
    }

    [Fact]
    public async Task AnUnknownOrderIs404()
    {
        Assert.Equal("Unknown order", await (await SendAsync(HttpMethod.Patch, "/api/orders/999", """{"quantity":1}""")).ErrorAsync(HttpStatusCode.NotFound));
        Assert.Equal("Unknown order", await (await SendAsync(HttpMethod.Delete, "/api/orders/999")).ErrorAsync(HttpStatusCode.NotFound));
        Assert.Equal("Unknown order", await (await SendAsync(HttpMethod.Delete, "/api/orders/abc")).ErrorAsync(HttpStatusCode.NotFound));
        Assert.Equal("Unknown order", await (await SendAsync(HttpMethod.Patch, "/api/orders/abc", """{"quantity":1}""")).ErrorAsync(HttpStatusCode.NotFound));
    }

    public static TheoryData<string, string, string, string, string> BadWrites => new()
    {
        { "insert: not an object", "POST", "/api/orders", "[1,2]", "Expected an order: a JSON object" },
        { "insert: text that isn't JSON", "POST", "/api/orders", "customer=Ann", "Expected an order: a JSON object" },
        { "insert: an unknown field", "POST", "/api/orders", """{"discount":5}""", "Unknown field: discount" },
        { "insert: a number as text", "POST", "/api/orders", """{"quantity":"3"}""", "quantity must be a whole number or null" },
        { "insert: a fraction for a whole number", "POST", "/api/orders", """{"quantity":1.5}""", "quantity must be a whole number or null" },
        { "insert: a text as a number", "POST", "/api/orders", """{"amount":"ten"}""", "amount must be a number or null" },
        { "insert: a date", "POST", "/api/orders", """{"ordered_on":"02.12.2026"}""", "ordered_on must be a date (YYYY-MM-DD) or null" },
        { "insert: a day that doesn't exist", "POST", "/api/orders", """{"ordered_on":"2026-02-30"}""", "ordered_on must be a date (YYYY-MM-DD) or null" },
        { "insert: a boolean", "POST", "/api/orders", """{"priority":"yes"}""", "priority must be true or false or null" },
        { "insert: a text", "POST", "/api/orders", """{"customer":{"first":"Ann"}}""", "customer must be a text or null" },
        { "update: an id in the body", "PATCH", "/api/orders/1", """{"id":2,"quantity":1}""", "The id can't be changed" },
        { "update: no fields", "PATCH", "/api/orders/1", "{}", "Expected the changed fields" },
        { "update: an unknown field", "PATCH", "/api/orders/1", """{"discount":5}""", "Unknown field: discount" },
        { "update: a wrong type", "PATCH", "/api/orders/1", """{"amount":"12"}""", "amount must be a number or null" },
    };

    [Theory]
    [MemberData(nameof(BadWrites))]
    public async Task AWriteThatIsntAnOrderIs422AndNothingChanged(string what, string method, string path, string body, string error)
    {
        Assert.True(await (await SendAsync(new HttpMethod(method), path, body)).ErrorAsync(HttpStatusCode.UnprocessableEntity) == error, what);
        AssertJson(Seeded, await OrdersAsync(app));
    }

    // ---- Demo only

    [Fact]
    public async Task XDemoFailFailsAWriteWith503AndNeverARead()
    {
        var fail = new Dictionary<string, string> { ["X-Demo-Fail"] = "1" };
        const string failed = "The demo failed this write on purpose";
        Assert.Equal(failed, await (await SendAsync(HttpMethod.Patch, "/api/orders/1", """{"quantity":1}""", headers: fail)).ErrorAsync(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(failed, await (await SendAsync(HttpMethod.Post, "/api/orders", "{}", headers: fail)).ErrorAsync(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(failed, await (await SendAsync(HttpMethod.Delete, "/api/orders/1", headers: fail)).ErrorAsync(HttpStatusCode.ServiceUnavailable));
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Get, "/api/orders", headers: fail)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/orders/query", Read, headers: fail)).StatusCode);
        Assert.Equal(HttpStatusCode.OK, (await SendAsync(HttpMethod.Post, "/api/orders/count", """{"filter":null}""", headers: fail)).StatusCode);
        AssertJson(Seeded, await OrdersAsync(app));
    }

    [Fact]
    public async Task StartOverRestoresTheSeededOrdersSameOriginOnlyAndAnIdIsNeverUsedTwice()
    {
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Patch, "/api/orders/1", """{"quantity":99}""")).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await SendAsync(HttpMethod.Delete, "/api/orders/2")).StatusCode);
        var added = await (await app.As().PostJsonAsync("/api/orders", "{}")).JsonAsync();

        foreach (var site in new[] { "cross-site", "same-site", "none" })
        {
            Assert.Equal("Start over works from this site's page only",
                await (await ResetAsync(app, site)).ErrorAsync(HttpStatusCode.Forbidden));
        }
        Assert.Equal(HttpStatusCode.Forbidden, (await ResetAsync(app, null)).StatusCode);
        Assert.Equal(99, (int)(await OrdersAsync(app))[0]!["quantity"]!);   // a refused reset changes nothing

        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(app)).StatusCode);
        AssertJson(Seeded, await OrdersAsync(app));
        var next = await (await app.As().PostJsonAsync("/api/orders", "{}")).JsonAsync();
        Assert.True((long)next!["id"]! > (long)added!["id"]!, "AUTOINCREMENT: an id is never used twice, even after a reset");
    }

    [Fact]
    public async Task TheDataPanelCountsTheOrdersAndListsWhatRecordsEditChanged()
    {
        AssertJson(JsonNode.Parse("""{"orders":"240 rows"}"""), await (await app.As().GetAsync("/demo/stored/records-load", Token)).JsonAsync());
        AssertJson(JsonNode.Parse("""{"orders":"240 rows"}"""), await (await app.As().GetAsync("/demo/stored/records-query", Token)).JsonAsync());
        await SendAsync(HttpMethod.Patch, "/api/orders/3", """{"quantity":1,"status":"cancelled"}""");
        await SendAsync(HttpMethod.Delete, "/api/orders/4");
        var added = await (await app.As().PostJsonAsync("/api/orders", """{"customer":"Ann"}""")).JsonAsync();

        var stored = (await (await app.As().GetAsync("/demo/stored/records-edit", Token)).JsonAsync())!.AsObject();
        Assert.Equal(["orders", "added", "changed", "removed"], stored.Select(p => p.Key));
        Assert.Equal("240 rows", (string?)stored["orders"]);
        AssertJson(new JsonArray(added), stored["added"]);
        var changed = new JsonObject { ["changed"] = new JsonArray("quantity", "status") };
        foreach (var (key, value) in Seeded[2]!.AsObject()) changed[key] = value?.DeepClone();
        changed["quantity"] = 1;
        changed["status"] = "cancelled";
        AssertJson(new JsonArray(changed), stored["changed"]);
        Assert.Equal("changed", stored["changed"]![0]!.AsObject().First().Key);
        AssertJson(new JsonArray(4), stored["removed"]);
    }

    private Task<HttpResponseMessage> QueryAsync(string body) => app.As().PostJsonAsync("/api/orders/query", body);

    private Task<HttpResponseMessage> SendAsync(HttpMethod method, string path, string? json = null, Dictionary<string, string>? headers = null) =>
        Send(app, method, path, json, headers: headers);
}

/// <summary>Requests and checks for the orders endpoints, shared by the records tests.</summary>
public static class OrdersApi
{
    public static readonly JsonArray Seeded =
        JsonNode.Parse(File.ReadAllText(Path.Combine(ExamplePagesTests.Root, "shared", "seed", "orders.json")))!.AsArray();

    public static Task<HttpResponseMessage> Send(TestApp app, HttpMethod method, string path, string? json = null, string? sandbox = null,
        Dictionary<string, string>? headers = null)
    {
        var request = new HttpRequestMessage(method, path) { Content = json is null ? null : Json(json) };
        foreach (var (name, value) in headers ?? []) request.Headers.Add(name, value);
        return app.As("alice", sandbox).SendAsync(request, Token);
    }

    public static async Task<JsonArray> OrdersAsync(TestApp app, string? sandbox = null) =>
        (await (await app.As("alice", sandbox).GetAsync("/api/orders", Token)).JsonAsync())!.AsArray();

    /// <summary>POST /demo/orders/reset with this Sec-Fetch-Site (null: none), as the page's fetch sends it.</summary>
    public static Task<HttpResponseMessage> ResetAsync(TestApp app, string? site = "same-origin", string? sandbox = null) =>
        Send(app, HttpMethod.Post, "/demo/orders/reset", sandbox: sandbox,
            headers: site is null ? null : new() { ["Sec-Fetch-Site"] = site });

    public static List<long> Ids(JsonNode? records) => records!.AsArray().Select(o => (long)o!["id"]!).ToList();

    public static void AssertJson(JsonNode? expected, JsonNode? actual) =>
        Assert.True(JsonNode.DeepEquals(expected, actual), $"Expected {expected?.ToJsonString()}\nbut got {actual?.ToJsonString()}");
}

/// <summary>
/// Demo only: on the demo, each visitor writes to their own copy of the seeded database (Demo/DemoSandbox.cs), so one
/// visitor's added, changed and removed orders never reach another. The demo_sid cookie picks the copy.
/// </summary>
public sealed class RecordsDemoModeTests
{
    [Fact]
    public async Task OneVisitorsWritesDontShowForAnotherAndTheSeedKeeps240Rows()
    {
        await using var app = new TestApp(new() { ["DEMO_MODE"] = "true" });
        var (ann, ben) = (Sandboxes.NewId(), Sandboxes.NewId());
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app, HttpMethod.Patch, "/api/orders/1", """{"quantity":99}""", ann)).StatusCode);
        Assert.Equal(HttpStatusCode.NoContent, (await Send(app, HttpMethod.Delete, "/api/orders/2", sandbox: ann)).StatusCode);
        Assert.Equal(HttpStatusCode.Created, (await Send(app, HttpMethod.Post, "/api/orders", """{"customer":"Ann"}""", ann)).StatusCode);

        var annOrders = await OrdersAsync(app, ann);
        Assert.Equal(99, (int)annOrders.Single(o => (long)o!["id"]! == 1)!["quantity"]!);
        Assert.DoesNotContain(annOrders, o => (long)o!["id"]! == 2);
        Assert.Equal(241, (long)annOrders[^1]!["id"]!);
        AssertJson(Seeded, await OrdersAsync(app, ben));
        Assert.Equal("240", app.Sql("SELECT COUNT(*) FROM orders").Single());   // the seed itself doesn't change
    }

    /// <summary>
    /// A sandbox copied before the orders existed: the first open in a new process migrates it (Demo/DemoSandbox.cs), so
    /// it gets the table and the seeded orders and keeps what the visitor stored.
    /// </summary>
    [Fact]
    public async Task ASandboxFromBeforeTheOrdersGetsThemAndKeepsItsOtherData()
    {
        await using var before = new TestApp(new() { ["DEMO_MODE"] = "true" });
        var sid = Sandboxes.NewId();
        var saved = await before.As("alice", sid).PostJsonAsync("/api/responses", """{"formId":"contact","data":{"q":"kept"}}""");
        Assert.Equal(HttpStatusCode.Created, saved.StatusCode);
        var copy = before.Services.GetRequiredService<Sandboxes>().DatabasePath(sid);
        before.Sql("DROP TABLE orders; DELETE FROM __EFMigrationsHistory WHERE MigrationId LIKE '%_AddOrders'", copy);
        Assert.Empty(before.Sql("SELECT name FROM sqlite_master WHERE name = 'orders'", copy));

        // The next process on the same DATA_DIR (a deploy): disposed first, so the folder outlives it
        await using var after = new TestApp(new() { ["DEMO_MODE"] = "true", ["DATA_DIR"] = before.DataDir });
        AssertJson(Seeded, await OrdersAsync(after, sid));
        Assert.Single(after.Sql("SELECT id FROM responses WHERE json_extract(data, '$.q') = 'kept'", copy));
    }

    [Fact]
    public async Task StartOverReseedsTheVisitorsOwnCopy()
    {
        await using var app = new TestApp(new() { ["DEMO_MODE"] = "true" });
        var (dee, eve) = (Sandboxes.NewId(), Sandboxes.NewId());
        await Send(app, HttpMethod.Delete, "/api/orders/9", sandbox: eve);
        await Send(app, HttpMethod.Delete, "/api/orders/9", sandbox: dee);
        Assert.Equal(HttpStatusCode.NoContent, (await ResetAsync(app, sandbox: dee)).StatusCode);
        Assert.Equal(240, (await OrdersAsync(app, dee)).Count);
        Assert.Equal(239, (await OrdersAsync(app, eve)).Count);
    }
}
