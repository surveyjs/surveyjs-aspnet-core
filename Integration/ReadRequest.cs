using System.Text.Json;
using System.Text.Json.Nodes;

namespace SurveyJsAspNetCore.Integration;

/// <summary>
/// The validated read request for server-side pagination: { skip, take, filter, sort }. The client sends
/// IDataSourceReadRequest with filter = toFilterTree(request.filter). Anything else answers 400 { error }.
/// The checks are plumbing; Endpoints/RecordsQuery.cs shows what the endpoint does with the result.
/// </summary>
/// <param name="Sort">The fields to sort by, the key last.</param>
public sealed record ReadRequest(int Skip, int Take, JsonObject? Filter, IReadOnlyList<(QueryField Field, bool Descending)> Sort)
{
    public const int MaxTake = 100;

    /// <summary>
    /// fields is the allowlist. The sort ends with key, unless the request already sorts by it: records with equal
    /// values keep one order from page to page.
    /// </summary>
    public static async Task<ReadRequest> FromAsync(HttpRequest request, IReadOnlyDictionary<string, QueryField> fields, string key)
    {
        var shape = new ErrorResponseException(StatusCodes.Status400BadRequest, "Expected { skip, take, filter, sort }");
        var body = await BodyAsync(request, ["skip", "take", "filter", "sort"]);
        if (body["sort"] is not JsonArray items)
        {
            throw shape;
        }
        if (!IsInt(body["skip"], out var skip) || skip < 0 || !IsInt(body["take"], out var take) || take < 1 || take > MaxTake)
        {
            throw new ErrorResponseException(StatusCodes.Status400BadRequest, $"skip must be 0 or more and take 1 to {MaxTake}");
        }

        var sort = new List<(string Name, QueryField Field, bool Descending)>();
        foreach (var item in items.Append(new JsonObject { ["field"] = key, ["direction"] = "asc" }))
        {
            var direction = item is JsonObject o ? Direction(o["direction"]) : null;
            if (item is not JsonObject sortItem || sortItem.Any(p => p.Key is not ("field" or "direction"))
                || sortItem["field"]?.GetValueKind() != JsonValueKind.String || direction is not ("asc" or "desc"))
            {
                throw shape;
            }
            var name = (string)sortItem["field"]!;
            if (!fields.TryGetValue(name, out var field))
            {
                throw new ErrorResponseException(StatusCodes.Status400BadRequest, $"Unknown field: {name}");
            }
            if (!sort.Any(s => s.Name == name))   // a field sorted twice keeps its first place
            {
                sort.Add((name, field, direction == "desc"));
            }
        }

        return new(skip, take, CheckedFilter(body["filter"]), sort.Select(s => (s.Field, s.Descending)).ToList());
    }

    /// <summary>The body of the optional count: { filter } → the checked tree, or null for no filter.</summary>
    public static async Task<JsonObject?> FilterFromAsync(HttpRequest request) =>
        CheckedFilter((await BodyAsync(request, ["filter"]))["filter"]);

    /// <summary>The JSON body as an object with exactly these keys.</summary>
    private static async Task<JsonObject> BodyAsync(HttpRequest request, string[] keys)
    {
        var body = await JsonBody.ReadObjectAsync(request);
        if (body is null || !body.Select(p => p.Key).Order().SequenceEqual(keys.Order()))
        {
            throw new ErrorResponseException(StatusCodes.Status400BadRequest, $"Expected {{ {string.Join(", ", keys)} }}");
        }
        return body;
    }

    private static JsonObject? CheckedFilter(JsonNode? tree)
    {
        if (tree is not null && !FilterTree.IsValid(tree))
        {
            throw new ErrorResponseException(StatusCodes.Status400BadRequest, "The filter is not valid");
        }
        return (JsonObject?)tree;
    }

    /// <summary>"asc" when the direction is missing or null, as the list sends it; anything not a text is null.</summary>
    private static string? Direction(JsonNode? node) => node is null ? "asc"
        : node.GetValueKind() == JsonValueKind.String ? (string)node! : null;

    /// <summary>A JSON integer: 10, not 10.0 or "10".</summary>
    private static bool IsInt(JsonNode? node, out int value)
    {
        value = 0;
        return node is JsonValue number && number.GetValueKind() == JsonValueKind.Number && number.TryGetValue(out value);
    }
}

/// <summary>A request body that should be a JSON object, read for the records endpoints.</summary>
public static class JsonBody
{
    /// <summary>The body as a JSON object, or null when it is anything else, text that isn't JSON included.</summary>
    public static async Task<JsonObject?> ReadObjectAsync(HttpRequest request)
    {
        using var reader = new StreamReader(request.Body);
        var text = await reader.ReadToEndAsync(request.HttpContext.RequestAborted);
        try
        {
            return JsonNode.Parse(text) as JsonObject;
        }
        catch (JsonException)
        {
            return null;
        }
    }
}
