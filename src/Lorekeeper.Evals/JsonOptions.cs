using System.Text.Json;

namespace Lorekeeper.Evals;

internal static class JsonOptions
{
    /// <summary>camelCase / snake_case-insensitive reading of dataset files.</summary>
    public static readonly JsonSerializerOptions Web = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = false,
    };

    public static readonly JsonSerializerOptions Report = new(JsonSerializerDefaults.Web)
    {
        PropertyNamingPolicy = JsonNamingPolicy.SnakeCaseLower,
        WriteIndented = true,
    };
}
