using System.Reflection;
using System.Text.Json;

namespace MaterialsAlstar.Services;

/// <summary>
/// Thread-safe helper to store and read dynamic Dev-defined custom fields inside
/// each entity's backward-compatible CustomFieldsJson column.
/// </summary>
public static class CustomFieldHelper
{
    private static readonly JsonSerializerOptions JsonOptions = new()
    {
        PropertyNameCaseInsensitive = true
    };

    public static Dictionary<string, string> ReadDictionary(object? entity)
    {
        if (entity == null) return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);

        var prop = entity.GetType().GetProperty("CustomFieldsJson", BindingFlags.Public | BindingFlags.Instance);
        var json = prop?.GetValue(entity) as string;
        if (string.IsNullOrWhiteSpace(json))
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }

        try
        {
            var parsed = JsonSerializer.Deserialize<Dictionary<string, string>>(json, JsonOptions);
            return parsed != null
                ? new Dictionary<string, string>(parsed, StringComparer.OrdinalIgnoreCase)
                : new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
        catch
        {
            return new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        }
    }

    public static string GetValue(object? entity, string fieldName)
    {
        if (entity == null || string.IsNullOrWhiteSpace(fieldName)) return string.Empty;
        var dict = ReadDictionary(entity);
        return dict.TryGetValue(fieldName.Trim(), out var val) ? (val ?? string.Empty) : string.Empty;
    }

    public static void SetValue(object? entity, string fieldName, string? value)
    {
        if (entity == null || string.IsNullOrWhiteSpace(fieldName)) return;

        var prop = entity.GetType().GetProperty("CustomFieldsJson", BindingFlags.Public | BindingFlags.Instance);
        if (prop == null || !prop.CanWrite) return;

        var dict = ReadDictionary(entity);
        var key = fieldName.Trim();
        var cleaned = value?.Trim();

        if (string.IsNullOrEmpty(cleaned))
        {
            dict.Remove(key);
        }
        else
        {
            dict[key] = cleaned;
        }

        prop.SetValue(entity, dict.Count == 0 ? string.Empty : JsonSerializer.Serialize(dict));
    }
}
