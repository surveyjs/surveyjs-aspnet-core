using System.Text.Json.Nodes;
using static SurveyJsAspNetCore.Tests.Http;

namespace SurveyJsAspNetCore.Tests;

/// <summary>The app the parity cases read from: they only read, so they share one.</summary>
public sealed class ParityApp : IAsyncDisposable
{
    public TestApp App { get; } = new();

    public ValueTask DisposeAsync() => App.DisposeAsync();
}

/// <summary>
/// POST /api/orders/query returns the records survey-core's own list returns when it filters and sorts the same
/// orders itself: shared/seed/records-parity.json, written by shared/seed/records-parity.mjs.
/// </summary>
public sealed class RecordsParityTests(ParityApp parity) : IClassFixture<ParityApp>
{
    /// <summary>
    /// The cases SQLite can't answer as the list does: what differs, and why. Each still runs. "order": the same
    /// records in another order. "records": other records. A case that starts to match fails, so it leaves this list.
    /// </summary>
    private static readonly Dictionary<string, (string Kind, string Why)> Differences = new()
    {
        ["contains non-ASCII, lower case"] = ("records", "SQLite's lower() changes ASCII letters only: 'Émile' keeps its 'É', so contains 'é' misses it. The list lowers with JavaScript's toLowerCase() and finds it."),
        ["anyof and not anyof"] = ("order", "Sorted by customer: SQLite compares code points, so names that start with Á, Å, É or Ø sort after Z. The list sorts with localeCompare(), which puts them among A, E and O."),
        ["sort text with _ and -"] = ("order", "SQLite sorts '-' (U+002D) before '_' (U+005F). The list's localeCompare() puts '_' first: 'USB_C hub' before 'USB-C cable'."),
        ["sort non-ASCII names"] = ("order", "SQLite compares code points, so names that start with Á, Å, É or Ø sort after Z. The list sorts with localeCompare(), which puts them among A, E and O."),
    };

    private static readonly JsonArray Cases =
        JsonNode.Parse(File.ReadAllText(Path.Combine(ExamplePagesTests.Root, "shared", "seed", "records-parity.json")))!["cases"]!.AsArray();

    public static TheoryData<string> Names() => new(Cases.Select(c => (string)c!["name"]!));

    [Theory]
    [MemberData(nameof(Names))]
    public async Task TheServerFiltersAndSortsAsTheListDoes(string name)
    {
        var parityCase = Cases.Single(c => (string?)c!["name"] == name)!;
        var expected = parityCase["ids"]!.AsArray().Select(id => (long)id!).ToList();
        var ids = new List<long>();
        int? total = null;
        for (var skip = 0; total is null || skip < total; skip += 100)
        {
            var body = new JsonObject
            {
                ["skip"] = skip, ["take"] = 100, ["filter"] = parityCase["filter"]?.DeepClone(), ["sort"] = parityCase["sort"]!.DeepClone(),
            };
            var answer = await parity.App.As().PostJsonAsync("/api/orders/query", body.ToJsonString());
            var page = await answer.JsonAsync();
            Assert.True(answer.IsSuccessStatusCode, $"{name}: {page?.ToJsonString()}");
            total = (int)page!["total"]!;
            ids.AddRange(OrdersApi.Ids(page["records"]));
        }

        if (Differences.TryGetValue(name, out var difference))
        {
            Assert.False(expected.SequenceEqual(ids), $"{name} matches the list now: remove it from Differences");
            if (difference.Kind == "order")
            {
                Assert.Equal(expected.Order(), ids.Order());
            }
            Assert.Skip(difference.Why);
        }
        Assert.Equal(expected.Count, total);
        Assert.True(expected.SequenceEqual(ids), $"{name}: {parityCase["expression"]}\nexpected {string.Join(",", expected)}\nbut got  {string.Join(",", ids)}");
    }
}
