using System.Text.RegularExpressions;
using Newtonsoft.Json;
using Newtonsoft.Json.Linq;

namespace RtLocalizer;

/// <summary>
/// Runtime localization extension methods.
/// Auto-loads translations.json + zh-cn.json on first GetLoc call.
/// Supports exact match + {0} pattern fallback for dynamic strings.
/// No entry point injection needed.
/// </summary>
public static class StringExtension
{
    private static Dictionary<string, string> _flatDict = new(StringComparer.Ordinal);
    private static readonly Dictionary<int, Dictionary<string, string>> _unitDict = new();
    private static readonly object _lock = new();
    private static bool _loaded;
    private static bool _loadAttempted;

    // ── Miss logging (capture untranslated strings at runtime) ────────
    private static readonly string? _missLogPath;
    private static readonly object _missLogLock = new();
    private static HashSet<string>? _missedSet; // dedup in memory

    static StringExtension()
    {
        // Enable miss logging by placing a ".log-misses" file next to the executable
        var baseDir = AppDomain.CurrentDomain.BaseDirectory;
        var flagFile = Path.Combine(baseDir, ".log-misses");
        if (File.Exists(flagFile))
        {
            _missLogPath = Path.Combine(baseDir, "getloc_misses.log");
            _missedSet = new HashSet<string>(StringComparer.Ordinal);
            System.Diagnostics.Debug.WriteLine($"[RtLocalizer] Miss logging enabled → {_missLogPath}");
        }
    }

    // ── Pattern matching (for entries with {0} placeholders) ──────────
    private static List<PatternEntry> _patterns = new();

    private struct PatternEntry
    {
        public Regex Regex;
        public string Template;  // translation with {0}/{1} etc. preserved
    }

    /// <summary>
    /// Convert a translation key containing {N} placeholders into a regex.
    /// Each {N} becomes a capture group (.*?) so we can extract the dynamic segment.
    /// </summary>
    private static PatternEntry BuildPattern(string key, string translation)
    {
        var escaped = Regex.Escape(key);
        // Replace escaped \{N\} with (.*?) capture groups
        var regexStr = Regex.Replace(escaped, @"\\\{(\d+)\\\}", m => "(.*?)");
        return new PatternEntry
        {
            Regex = new Regex("^" + regexStr + "$", RegexOptions.Compiled),
            Template = translation,
        };
    }

    /// <summary>
    /// Rebuild pattern list from current _flatDict.
    /// Called after loading new data.
    /// </summary>
    private static void RebuildPatterns()
    {
        var list = new List<PatternEntry>();
        foreach (var kvp in _flatDict)
        {
            if (kvp.Key.Contains('{'))
            {
                // Quick check: contains \{N\} pattern
                if (Regex.IsMatch(kvp.Key, @"\{\d+\}"))
                    list.Add(BuildPattern(kvp.Key, kvp.Value));
            }
        }
        _patterns = list;
        if (list.Count > 0)
            System.Diagnostics.Debug.WriteLine($"[RtLocalizer] Built {list.Count} pattern matchers");
    }

    /// <summary>
    /// Try pattern fallback: match input against {0} patterns,
    /// extract dynamic segments, substitute into translation template.
    /// </summary>
    private static string? TryPatternMatch(string text)
    {
        var patterns = _patterns;  // read once (reference assignment is atomic)
        foreach (var p in patterns)
        {
            var m = p.Regex.Match(text);
            if (!m.Success) continue;

            // Collect captured groups (skip group 0 = full match)
            var args = new string[m.Groups.Count - 1];
            for (int i = 1; i < m.Groups.Count; i++)
                args[i - 1] = m.Groups[i].Value;

            try
            {
                return string.Format(p.Template, args);
            }
            catch
            {
                // If format string is invalid, fall through to next pattern
                continue;
            }
        }
        return null;
    }

    // ── Load ──────────────────────────────────────────────────────────

    /// <summary>
    /// Load translation data. Supports both flat and legacy unit formats.
    /// </summary>
    public static void LoadFromJson(string filePath)
    {
        try
        {
            var json = File.ReadAllText(filePath);
            var obj = JObject.Parse(json);

            if (obj["entries"] is JObject entriesObj)
            {
                var flat = new Dictionary<string, string>(StringComparer.Ordinal);
                foreach (var kv in entriesObj.Properties())
                {
                    var val = kv.Value.ToString();
                    if (val != null) flat[kv.Name] = val;
                }
                lock (_lock)
                {
                    foreach (var kvp in flat)
                        _flatDict[kvp.Key] = kvp.Value;
                    RebuildPatterns();
                    _loaded = true;
                }
                System.Diagnostics.Debug.WriteLine($"[RtLocalizer] Loaded {flat.Count} entries from {filePath}");
                return;
            }

            var data = JsonConvert.DeserializeObject<Dictionary<string, Dictionary<string, string>>>(json);
            if (data == null) return;

            lock (_lock)
            {
                foreach (var kv in data)
                {
                    if (int.TryParse(kv.Key, out int unitId))
                    {
                        _unitDict[unitId] = new Dictionary<string, string>(kv.Value, StringComparer.Ordinal);
                        foreach (var kvp in kv.Value)
                            _flatDict[kvp.Key] = kvp.Value;
                    }
                }
                RebuildPatterns();
                _loaded = true;
            }
        }
        catch (Exception ex)
        {
            System.Diagnostics.Debug.WriteLine($"[RtLocalizer] Load failed for {filePath}: {ex.Message}");
        }
    }

    private static void EnsureLoaded()
    {
        if (_loaded || _loadAttempted) return;
        lock (_lock)
        {
            if (_loaded || _loadAttempted) return;
            _loadAttempted = true;
        }
        try
        {
            var dir = AppDomain.CurrentDomain.BaseDirectory;
            foreach (var file in new[] { "translations.json", "zh-cn.json" })
            {
                var path = Path.Combine(dir, file);
                if (File.Exists(path)) LoadFromJson(path);
            }
        }
        catch { }
    }

    // ── GetLoc (exact + pattern fallback) ─────────────────────────────

    public static string GetLoc(this string text)
    {
        if (string.IsNullOrEmpty(text)) return text;
        EnsureLoaded();
        lock (_lock)
        {
            if (_flatDict.TryGetValue(text, out var t)) return t;
        }
        // Pattern fallback (lock-free: _patterns is replaced atomically)
        var match = TryPatternMatch(text);
        if (match != null) return match;
        LogMiss(text);
        return text;
    }

    // ── Rendering wrapper methods ─────────────────────────────────────
    // These replace callvirt/newobj at rendering call sites to translate text on-the-fly.
    // No compile-time dependency on SharpDX/WinForms — uses dynamic dispatch at runtime.

    public static void SetTextLoc(object control, string text)
    {
        dynamic c = control;
        c.Text = text.GetLoc();
    }

    public static object CreateTextLayoutLoc(object factory, string text,
        object textFormat, float width, float height)
    {
        var t = Type.GetType("SharpDX.DirectWrite.TextLayout, SharpDX.DirectWrite");
        if (t == null) return null!;
        return Activator.CreateInstance(t, factory, text.GetLoc(), textFormat, width, height)!;
    }

    public static void DrawTextLoc(object target, string text,
        object textFormat, object layoutRect, object brush)
    {
        dynamic tgt = target;
        tgt.DrawText(text.GetLoc(), textFormat, layoutRect, brush);
    }

    public static string GetLoc(this string text, int unitId)
    {
        if (string.IsNullOrEmpty(text)) return text;
        EnsureLoaded();
        lock (_lock)
        {
            if (_flatDict.TryGetValue(text, out var t)) return t;
            if (_unitDict.TryGetValue(unitId, out var u) && u.TryGetValue(text, out var ut)) return ut;
        }
        var match = TryPatternMatch(text);
        if (match != null) return match;
        LogMiss(text);
        return text;
    }

    // ── Miss logging ──────────────────────────────────────────────────

    private static void LogMiss(string text)
    {
        if (_missLogPath == null || _missedSet == null) return;
        lock (_missLogLock)
        {
            if (!_missedSet.Add(text)) return; // already logged this session
        }
        try
        {
            var line = $"{DateTime.Now:HH:mm:ss.fff}\t{EscapeLog(text)}{Environment.NewLine}";
            File.AppendAllText(_missLogPath, line);
        }
        catch { }
    }

    private static string EscapeLog(string s)
    {
        if (s.Contains('\t') || s.Contains('\n') || s.Contains('\r'))
            return "\"" + s.Replace("\"", "\"\"") + "\"";
        return s;
    }
}
