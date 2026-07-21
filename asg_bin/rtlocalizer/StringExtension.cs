using System.Text.Json;

namespace RtLocalizer;

/// <summary>
/// Runtime localization extension methods.
/// Patched assembly calls text.GetLoc(unitId) to replace strings at runtime.
/// </summary>
public static class StringExtension
{
    private static readonly Dictionary<int, Dictionary<string, string>> _dict = new();
    private static bool _loaded;

    /// <summary>
    /// Load translation data from a zh-cn.json file.
    /// Called once at game init by the mod loader.
    /// </summary>
    public static void LoadFromJson(string filePath)
    {
        try
        {
            var json = File.ReadAllText(filePath);
            var data = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(json);
            if (data == null) return;

            lock (_dict)
            {
                _dict.Clear();
                foreach (var kv in data)
                {
                    if (int.TryParse(kv.Key, out int unitId))
                    {
                        _dict[unitId] = kv.Value;
                    }
                }
                _loaded = true;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[RtLocalizer] Load failed: {ex.Message}");
        }
    }

    /// <summary>
    /// Register a pre-loaded translation dictionary.
    /// </summary>
    public static void RegisterDictionary(int unitId, Dictionary<string, string> translations)
    {
        lock (_dict)
        {
            _dict[unitId] = new Dictionary<string, string>(translations, StringComparer.Ordinal);
            _loaded = true;
        }
    }

    /// <summary>
    /// Look up <paramref name="text"/> in the translation dictionary for <paramref name="unitId"/>.
    /// Returns the translated text if found, or the original text if not.
    /// </summary>
    public static string GetLoc(this string text, int unitId)
    {
        if (string.IsNullOrEmpty(text)) return text;

        Dictionary<string, string>? unitDict;
        lock (_dict)
        {
            if (!_dict.TryGetValue(unitId, out unitDict))
                return text;
        }

        if (unitDict.TryGetValue(text, out var translated))
            return translated;

        return text;
    }
}
