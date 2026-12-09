using System.Globalization;
using System.Linq.Expressions;
using System.Reflection;
using System.Text.Json;
using System.Text.Json.Nodes;
using System.Text.RegularExpressions;
using Microsoft.EntityFrameworkCore;
using Microsoft.EntityFrameworkCore.Query;

namespace SurveyJsAspNetCore.Integration;

/// <summary>
/// A field the filter and the sort may name: its column, a lambda over the entity, and its type ("string", "number",
/// "date" for a "YYYY-MM-DD" text, or "boolean"). The allowlist is code, never request data.
/// </summary>
public sealed record QueryField(LambdaExpression Column, string Type)
{
    public static QueryField Text<T>(Expression<Func<T, string?>> column) => new(column, "string");

    public static QueryField Number<T>(Expression<Func<T, double?>> column) => new(column, "number");

    public static QueryField Date<T>(Expression<Func<T, string?>> column) => new(column, "date");

    public static QueryField Boolean<T>(Expression<Func<T, bool?>> column) => new(column, "boolean");
}

/// <summary>
/// A filter tree, toFilterTree(request.filter) in the browser, applied to an EF Core query. The tree's shape is
/// survey-core's filter-tree.schema.json, and its meaning is the list's own filter, as survey-core/query renders it
/// for a Node server:
/// - each condition is two-valued: a null field is never equal, greater or containing, and always "not" it;
/// - text compares trimmed and case-insensitively, and contains is a substring with % and _ taken literally;
/// - a value is coerced to its field's type ("10" is 10 for a number field).
/// Every value of the tree reaches SQL as a parameter.
/// </summary>
public static partial class FilterTree
{
    private static readonly Dictionary<string, string> Operators = new()
    {
        ["equal"] = "scalar", ["notequal"] = "scalar", ["greater"] = "scalar", ["less"] = "scalar",
        ["greaterorequal"] = "scalar", ["lessorequal"] = "scalar", ["contains"] = "scalar", ["notcontains"] = "scalar",
        ["anyof"] = "list", ["noneof"] = "list", ["allof"] = "list", ["empty"] = "none", ["notempty"] = "none",
    };

    #region sjs:records-query.filter
    /// <summary>Translate the validated filter tree into query conditions with bound parameters</summary>
    public static IQueryable<T> Apply<T>(IQueryable<T> query, JsonObject? tree, IReadOnlyDictionary<string, QueryField> fields)
    {
        if (tree is null) return query;
        var row = Expression.Parameter(typeof(T), "row");
        return query.Where(Expression.Lambda<Func<T, bool>>(Node(tree, row, fields), row));
    }

    private static Expression Node(JsonObject node, ParameterExpression row, IReadOnlyDictionary<string, QueryField> fields) =>
        node.First().Key switch
        {
            "and" => node["and"]!.AsArray().Select(item => Node(item!.AsObject(), row, fields)).Aggregate(Expression.AndAlso),
            "or" => node["or"]!.AsArray().Select(item => Node(item!.AsObject(), row, fields)).Aggregate(Expression.OrElse),
            "not" => Expression.Not(Node(node["not"]!.AsObject(), row, fields)),
            "const" => Expression.Constant((bool)node["const"]!),
            _ => Prepare(node, fields) is Prepared c ? Condition(c, row) : Expression.Constant(false),
        };

    private static Expression Condition(Prepared c, ParameterExpression row)
    {
        var column = ReplacingExpressionVisitor.Replace(c.Field.Column.Parameters[0], row, c.Field.Column.Body);
        var isText = c.Field.Type == "string";
        Expression Is(Expression test) => Expression.AndAlso(Expression.NotEqual(column, Null(column)), test);
        // Include null values in negated comparisons to match filtering in the browser
        Expression IsNot(Expression test) => Expression.OrElse(Expression.Equal(column, Null(column)), Expression.Not(test));
        Expression Equal() => Expression.Equal(Compared(column, isText), Bound(ComparedValue(c.Value, isText), column.Type));
        Expression In() => Expression.Call(typeof(Enumerable), nameof(Enumerable.Contains), [column.Type],
            Bound(TypedArray(((object?[])c.Value!).Select(v => ComparedValue(v, isText)), column.Type)), Compared(column, isText));
        Expression Like(string text) => Expression.Call(LikeMethod, Expression.Constant(EF.Functions),
            LowerText(column, isText), Bound(LikePattern(text), typeof(string)), Expression.Constant("!"));

        return c.Op switch
        {
            "equal" => Is(Equal()),
            "notequal" => IsNot(Equal()),
            "greater" => Is(Compare(column, c.Value, ExpressionType.GreaterThan)),
            "less" => Is(Compare(column, c.Value, ExpressionType.LessThan)),
            // Apply trimmed, case-insensitive text equality in inclusive comparisons
            "greaterorequal" => Is(Expression.OrElse(Equal(), Compare(column, c.Value, ExpressionType.GreaterThan))),
            "lessorequal" => Is(Expression.OrElse(Equal(), Compare(column, c.Value, ExpressionType.LessThan))),
            "contains" => Is(Like((string)c.Value!)),
            "notcontains" => IsNot(Like((string)c.Value!)),
            "allof" => Is(((string[])c.Value!).Select(Like).Aggregate(Expression.AndAlso)),
            "anyof" => Is(In()),
            "noneof" => IsNot(In()),
            "empty" => isText
                ? Expression.OrElse(Expression.Equal(column, Null(column)), Expression.Equal(column, Expression.Constant("")))
                : Expression.Equal(column, Null(column)),
            _ => isText // notempty
                ? Expression.AndAlso(Expression.NotEqual(column, Null(column)), Expression.NotEqual(column, Expression.Constant("")))
                : Expression.NotEqual(column, Null(column)),
        };
    }
    #endregion

    /// <summary>True when node has the shape filter-tree.schema.json describes.</summary>
    public static bool IsValid(JsonNode? node)
    {
        if (node is not JsonObject obj || obj.Count == 0)
        {
            return false;
        }
        var keys = obj.Select(p => p.Key).ToArray();
        foreach (var kind in new[] { "and", "or" })
        {
            if (obj.ContainsKey(kind))
            {
                return keys.Length == 1 && obj[kind] is JsonArray items && items.Count >= 2 && items.All(IsValid);
            }
        }
        if (obj.ContainsKey("not"))
        {
            return keys.Length == 1 && IsValid(obj["not"]);
        }
        if (obj.ContainsKey("const"))
        {
            return keys.Length == 1 && obj["const"] is JsonValue c && c.GetValueKind() is JsonValueKind.True or JsonValueKind.False;
        }
        if (keys.Any(k => k is not ("field" or "op" or "value")) || !IsText(obj["field"], out var field) || field == ""
            || !IsText(obj["op"], out var op) || !Operators.TryGetValue(op, out var arity))
        {
            return false;
        }
        return arity switch
        {
            "none" => !obj.ContainsKey("value"),
            "scalar" => obj.ContainsKey("value") && IsScalar(obj["value"]),
            _ => obj["value"] is JsonArray list && list.Count > 0 && list.All(IsScalar),
        };
    }

    /// <summary>
    /// The read request's sort, as the list sorts on its own: empty values last in both directions, and text by its
    /// lower case. The sort ends with the key, so records with equal values keep one order from page to page.
    /// </summary>
    public static IQueryable<T> OrderBy<T>(IQueryable<T> query, IEnumerable<(QueryField Field, bool Descending)> sort)
    {
        var expression = query.Expression;
        var first = true;
        foreach (var (field, descending) in sort)
        {
            var column = field.Column.Body;
            var isText = field.Type == "string";
            Expression empty = isText
                ? Expression.OrElse(Expression.Equal(column, Null(column)), Expression.Equal(column, Expression.Constant("")))
                : Expression.Equal(column, Null(column));
            expression = Sort<T>(expression, Expression.Lambda(empty, field.Column.Parameters), first ? "OrderBy" : "ThenBy");
            var value = isText ? Expression.Call(column, ToLowerMethod) : column;
            expression = Sort<T>(expression, Expression.Lambda(value, field.Column.Parameters), descending ? "ThenByDescending" : "ThenBy");
            first = false;
        }
        return query.Provider.CreateQuery<T>(expression);
    }

    private static Expression Sort<T>(Expression source, LambdaExpression key, string method) =>
        Expression.Call(typeof(Queryable), method, [typeof(T), key.ReturnType], source, Expression.Quote(key));

    /// <summary>
    /// One condition after the field lookup and the coercion to the field's type, or null where the list matches no
    /// record whatever its values ("contains ''" is false), as survey-core/query folds them. "= ''" is "empty", as
    /// toFilterTree writes it.
    /// </summary>
    private static Prepared? Prepare(JsonObject node, IReadOnlyDictionary<string, QueryField> fields)
    {
        var name = (string)node["field"]!;
        var field = fields.GetValueOrDefault(name) ?? throw new ErrorResponseException(400, $"Unknown field: {name}");
        var op = (string)node["op"]!;
        var value = Scalar(node["value"]);
        switch (op)
        {
            case "empty" or "notempty":
                return new(field, op, null);
            case "equal" or "notequal" when value is "":
                return new(field, op == "equal" ? "empty" : "notempty", null);
            case "contains" or "notcontains":
                // the list: contains of "" or a falsy value is false for every record, and so is notcontains ""
                return value is "" || (op == "contains" && IsFalsy(value)) ? null : new(field, op, AsText(value));
            case "allof":
                // on a text: every item is a substring; a falsy item matches nothing
                var items = node["value"]!.AsArray().Select(Scalar).ToArray();
                return items.Any(IsFalsy) ? null : new(field, op, items.Select(AsText).ToArray());
            case "anyof" or "noneof":
                return new(field, op, node["value"]!.AsArray().Select(item => Coerce(field.Type, Scalar(item))).ToArray());
            default:
                return new(field, op, Coerce(field.Type, value));
        }
    }

    private sealed record Prepared(QueryField Field, string Op, object? Value);

    /// <summary>A value of the tree as its field's type: the tree keeps what the expression typed ("10" is a text).</summary>
    private static object? Coerce(string type, object? value)
    {
        var invalid = new ErrorResponseException(400, "The filter is not valid");
        return type switch
        {
            "number" => value switch
            {
                double number => number,
                string text when double.TryParse(text.Trim(), NumberStyles.Float, CultureInfo.InvariantCulture, out var number) => number,
                _ => throw invalid,
            },
            "boolean" => value switch
            {
                bool flag => flag,
                string text when text.ToLowerInvariant() is "true" or "false" => text.ToLowerInvariant() == "true",
                _ => throw invalid,
            },
            "date" => value is string date && IsDate(date) ? date : throw invalid,
            _ => AsText(value),
        };
    }

    /// <summary>A JSON scalar as a string, a double or a bool.</summary>
    private static object? Scalar(JsonNode? node) => node?.GetValueKind() switch
    {
        JsonValueKind.String => (string)node!,
        JsonValueKind.Number => (double)node!,
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        _ => null,
    };

    /// <summary>The column as the equality reads it: a text trimmed and in lower case.</summary>
    private static Expression Compared(Expression column, bool isText) =>
        isText ? Expression.Call(Expression.Call(column, TrimMethod), ToLowerMethod) : column;

    private static object? ComparedValue(object? value, bool isText) =>
        isText ? ((string)value!).Trim().ToLowerInvariant() : value;

    /// <summary>greater and less: a text or a date by its characters, a number or a boolean by its value.</summary>
    private static Expression Compare(Expression column, object? value, ExpressionType op)
    {
        if (column.Type == typeof(string))
        {
            var compare = Expression.Call(StringCompareMethod, column, Bound(value, typeof(string)));
            return Expression.MakeBinary(op, compare, Expression.Constant(0));
        }
        if (column.Type == typeof(bool?))
        {
            // as SQLite stores it: 1 or 0
            column = Expression.Condition(Expression.Equal(column, Expression.Constant(true, typeof(bool?))),
                Expression.Constant(1, typeof(int?)), Expression.Constant(0, typeof(int?)));
            value = (bool)value! ? 1 : 0;
        }
        return Expression.MakeBinary(op, column, Bound(value, column.Type));
    }

    /// <summary>The column as contains reads it: a number or a date as its text, in lower case.</summary>
    private static Expression LowerText(Expression column, bool isText)
    {
        if (isText)
        {
            return Expression.Call(column, ToLowerMethod);
        }
        // the stored value, not the double? the number field compares: a whole number reads "10", not "10.0"
        while (column is UnaryExpression { NodeType: ExpressionType.Convert } convert)
        {
            column = convert.Operand;
        }
        if (Nullable.GetUnderlyingType(column.Type) is not null)
        {
            column = Expression.Property(column, "Value");
        }
        var text = column.Type == typeof(string) ? column : Expression.Call(column, column.Type.GetMethod("ToString", Type.EmptyTypes)!);
        return Expression.Call(text, ToLowerMethod);
    }

    /// <summary>"%&lt;text&gt;%" in lower case, with LIKE's own characters escaped by "!".</summary>
    private static string LikePattern(string text) =>
        "%" + text.ToLowerInvariant().Replace("!", "!!").Replace("%", "!%").Replace("_", "!_") + "%";

    /// <summary>A scalar as JavaScript's String() writes it, which is what the list compares a text with.</summary>
    private static string AsText(object? value) => value switch
    {
        bool flag => flag ? "true" : "false",
        double number when Math.Floor(number) == number && Math.Abs(number) < 1e15 => ((long)number).ToString(CultureInfo.InvariantCulture),
        double number => number.ToString("R", CultureInfo.InvariantCulture).ToLowerInvariant(),
        _ => (string?)value ?? "",
    };

    /// <summary>JavaScript's falsy scalars: "", 0 and false.</summary>
    private static bool IsFalsy(object? value) => value is "" or 0d or false;

    private static bool IsScalar(JsonNode? node) => node?.GetValueKind() switch
    {
        JsonValueKind.String or JsonValueKind.True or JsonValueKind.False => true,
        JsonValueKind.Number => double.IsFinite((double)node!),
        _ => false,
    };

    private static bool IsText(JsonNode? node, out string text)
    {
        text = node?.GetValueKind() == JsonValueKind.String ? (string)node! : "";
        return node?.GetValueKind() == JsonValueKind.String;
    }

    /// <summary>"YYYY-MM-DD" for a calendar date, or ISO 8601 with an offset for a moment, as toFilterTree writes dates.</summary>
    private static bool IsDate(string value)
    {
        var m = DatePattern().Match(value);
        return m.Success && int.Parse(m.Groups[2].Value) is >= 1 and <= 12 && int.Parse(m.Groups[3].Value) >= 1
            && int.Parse(m.Groups[3].Value) <= DateTime.DaysInMonth(int.Parse(m.Groups[1].Value), int.Parse(m.Groups[2].Value));
    }

    [GeneratedRegex(@"^(\d{4})-(\d{2})-(\d{2})(T([01]\d|2[0-3]):[0-5]\d(:[0-5]\d(\.\d{1,3})?)?(Z|[+-]([01]\d|2[0-3]):[0-5]\d))?$")]
    private static partial Regex DatePattern();

    private static ConstantExpression Null(Expression column) => Expression.Constant(null, column.Type);

    /// <summary>A value as EF Core binds it: read from an object, as a closure would, so it becomes a parameter.</summary>
    private static MemberExpression Bound(object? value, Type type)
    {
        var holder = Activator.CreateInstance(typeof(Box<>).MakeGenericType(type), value)!;
        return Expression.Property(Expression.Constant(holder), "Value");
    }

    private static MemberExpression Bound(Array values) => Bound(values, values.GetType());

    private static Array TypedArray(IEnumerable<object?> values, Type type)
    {
        var items = values.ToArray();
        var array = Array.CreateInstance(type, items.Length);
        for (var i = 0; i < items.Length; i++)
        {
            array.SetValue(items[i], i);
        }
        return array;
    }

    private sealed class Box<T>(T value)
    {
        public T Value { get; } = value;
    }

    private static readonly MethodInfo TrimMethod = typeof(string).GetMethod(nameof(string.Trim), Type.EmptyTypes)!;
    private static readonly MethodInfo ToLowerMethod = typeof(string).GetMethod(nameof(string.ToLower), Type.EmptyTypes)!;
    private static readonly MethodInfo StringCompareMethod = typeof(string).GetMethod(nameof(string.Compare), [typeof(string), typeof(string)])!;
    private static readonly MethodInfo LikeMethod = typeof(DbFunctionsExtensions).GetMethod(nameof(DbFunctionsExtensions.Like),
        [typeof(DbFunctions), typeof(string), typeof(string), typeof(string)])!;
}
