using System.Globalization;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using SurveyJsAspNetCore.Data;

namespace SurveyJsAspNetCore.Integration;

/// <summary>
/// The orders table as the Work with Records examples write it: the checked values of a write, and the route's id
/// as a key. Plumbing: Endpoints/Records*.cs show what the endpoints do.
/// </summary>
public static partial class Orders
{
    /// <summary>The fields a client may write, and their types. "id" is the key: the database assigns it.</summary>
    private static readonly Dictionary<string, string> Writable = new()
    {
        ["customer"] = "string", ["country"] = "string", ["product"] = "string", ["quantity"] = "integer",
        ["amount"] = "number", ["ordered_on"] = "date", ["status"] = "string", ["priority"] = "boolean",
    };

    private static readonly Dictionary<string, string> TypeNames = new()
    {
        ["string"] = "a text", ["integer"] = "a whole number", ["number"] = "a number",
        ["date"] = "a date (YYYY-MM-DD)", ["boolean"] = "true or false",
    };

    /// <summary>
    /// The fields of a write, checked: 422 { error } for an unknown field or a value of the wrong type. An id in the
    /// body is ignored on insert (the database assigns it) and refused on update (it can't change). An update needs
    /// at least one field: the list sends the changed ones.
    /// </summary>
    public static async Task<OrderValues> ValuesAsync(HttpRequest request, bool update = false)
    {
        var body = await JsonBody.ReadObjectAsync(request) ?? throw Unprocessable("Expected an order: a JSON object");
        var values = new Dictionary<string, JsonNode?>();
        foreach (var (field, value) in body)
        {
            if (field == "id")
            {
                if (update) throw Unprocessable("The id can't be changed");
                continue;
            }
            var type = Writable.GetValueOrDefault(field) ?? throw Unprocessable($"Unknown field: {field}");
            if (value is not null && !IsOfType(type, value))
            {
                throw Unprocessable($"{field} must be {TypeNames[type]} or null");
            }
            values[field] = value;
        }
        if (update && values.Count == 0) throw Unprocessable("Expected the changed fields");
        return new(values);
    }

    /// <summary>The route's id as the table's key, or null for an id no order can have ("abc").</summary>
    public static long? Key(string id) =>
        long.TryParse(id, NumberStyles.None, CultureInfo.InvariantCulture, out var key) ? key : null;

    /// <summary>Today as an order date: "YYYY-MM-DD", in UTC.</summary>
    public static string Today() => DateTime.UtcNow.ToString("yyyy-MM-dd", CultureInfo.InvariantCulture);

    private static ErrorResponseException Unprocessable(string message) => new(StatusCodes.Status422UnprocessableEntity, message);

    private static bool IsOfType(string type, JsonNode value)
    {
        var kind = value.GetValueKind();
        return type switch
        {
            "string" => kind == JsonValueKind.String,
            "integer" => kind == JsonValueKind.Number && value.AsValue().TryGetValue<long>(out _),
            "number" => kind == JsonValueKind.Number,
            "date" => kind == JsonValueKind.String && DateTime.TryParseExact((string)value!, "yyyy-MM-dd",
                CultureInfo.InvariantCulture, DateTimeStyles.None, out _) && Date().IsMatch((string)value!),
            _ => kind is JsonValueKind.True or JsonValueKind.False,
        };
    }

    [GeneratedRegex(@"^\d{4}-\d{2}-\d{2}$")]
    private static partial Regex Date();
}

/// <summary>The checked fields of a write.</summary>
public sealed class OrderValues(IReadOnlyDictionary<string, JsonNode?> values)
{
    /// <summary>Set the sent fields on the order and leave the others as they are. A cleared check box is false.</summary>
    public void ApplyTo(Order order)
    {
        foreach (var (field, value) in values)
        {
            switch (field)
            {
                case "customer": order.Customer = (string?)value; break;
                case "country": order.Country = (string?)value; break;
                case "product": order.Product = (string?)value; break;
                case "quantity": order.Quantity = (long?)value; break;
                case "amount": order.Amount = (double?)value; break;
                case "ordered_on": order.OrderedOn = (string?)value; break;
                case "status": order.Status = (string?)value; break;
                case "priority": order.Priority = (bool?)value ?? false; break;
            }
        }
    }
}
