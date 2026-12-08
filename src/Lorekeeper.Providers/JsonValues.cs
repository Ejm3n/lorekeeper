using System.Text.Json;
using Lorekeeper.Core.Llm;

namespace Lorekeeper.Providers;

/// <summary>Converts between System.Text.Json values (what the vendor SDKs use) and plain CLR values (what Core uses).</summary>
internal static class JsonValues
{
    public static object? ToClr(JsonElement element) => element.ValueKind switch
    {
        JsonValueKind.String => element.GetString(),
        JsonValueKind.Number => element.TryGetInt64(out var l) ? l : element.GetDouble(),
        JsonValueKind.True => true,
        JsonValueKind.False => false,
        JsonValueKind.Object => element.EnumerateObject().ToDictionary(p => p.Name, p => ToClr(p.Value), StringComparer.Ordinal),
        JsonValueKind.Array => element.EnumerateArray().Select(ToClr).ToList(),
        _ => null,
    };

    public static ToolArguments ToArguments(IReadOnlyDictionary<string, JsonElement> input) =>
        new(input.ToDictionary(p => p.Key, p => ToClr(p.Value), StringComparer.Ordinal));

    public static ToolArguments ParseArguments(string json)
    {
        if (string.IsNullOrWhiteSpace(json))
        {
            return ToolArguments.Empty;
        }

        using var document = JsonDocument.Parse(json);
        return document.RootElement.ValueKind == JsonValueKind.Object
            ? new ToolArguments(document.RootElement.EnumerateObject().ToDictionary(p => p.Name, p => ToClr(p.Value), StringComparer.Ordinal))
            : ToolArguments.Empty;
    }

    public static Dictionary<string, JsonElement> ToElements(ToolArguments arguments) =>
        arguments.Values.ToDictionary(p => p.Key, p => JsonSerializer.SerializeToElement(p.Value), StringComparer.Ordinal);

    public static string ToElementsJson(ToolArguments arguments) => JsonSerializer.Serialize(ToElements(arguments));

    /// <summary>JSON Schema "properties" for a tool, shared by both vendors.</summary>
    public static Dictionary<string, JsonElement> SchemaProperties(ToolSpec tool) =>
        tool.Parameters.ToDictionary(
            p => p.Name,
            p =>
            {
                var schema = new Dictionary<string, object>
                {
                    ["type"] = p.Type switch
                    {
                        ParameterType.String => "string",
                        ParameterType.Integer => "integer",
                        ParameterType.Boolean => "boolean",
                        _ => throw new NotSupportedException(p.Type.ToString()),
                    },
                    ["description"] = p.Description,
                };
                if (p.AllowedValues.Count > 0)
                {
                    schema["enum"] = p.AllowedValues;
                }

                return JsonSerializer.SerializeToElement(schema);
            },
            StringComparer.Ordinal);

    public static List<string> RequiredNames(ToolSpec tool) => tool.Parameters.Where(p => p.Required).Select(p => p.Name).ToList();

    public static string SchemaJson(ToolSpec tool) => JsonSerializer.Serialize(new Dictionary<string, object>
    {
        ["type"] = "object",
        ["properties"] = SchemaProperties(tool),
        ["required"] = RequiredNames(tool),
        ["additionalProperties"] = false,
    });
}
