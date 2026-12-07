using System.Globalization;
using System.Runtime.CompilerServices;
using System.Text.Json;
using System.Windows;
using System.Windows.Controls;
using System.Windows.Controls.Primitives;
using System.Windows.Data;
using System.Windows.Media;
using System.Windows.Media.Media3D;
using System.Windows.Threading;

namespace PcMonitor.Core;

public static class LocalizationManager
{
    private sealed class OriginalText
    {
        public OriginalText(string value) => Value = value;
        public string Value { get; set; }
        public string LastApplied { get; set; } = string.Empty;
        public bool HasApplied { get; set; }
    }

    private sealed class RefreshState
    {
        public RefreshState(DependencyObject root) => Root = new WeakReference<DependencyObject>(root);
        public WeakReference<DependencyObject> Root { get; }
        public DispatcherTimer? Timer { get; set; }
    }

    private static readonly ConditionalWeakTable<DependencyObject, OriginalText> Originals = new();
    private static readonly ConditionalWeakTable<DependencyObject, RefreshState> RefreshTimers = new();
    private static string _language = "ru";
    private static readonly Dictionary<string, string> Ru = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> EnUs = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> EnGb = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> Zh = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> LooseEn = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> LooseZh = new(StringComparer.OrdinalIgnoreCase);
    private static readonly Dictionary<string, string> SystemRewriteEnUs = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> SystemRewriteEnGb = new(StringComparer.Ordinal);
    private static readonly Dictionary<string, string> SystemRewriteZh = new(StringComparer.Ordinal);

    static LocalizationManager()
    {
        LoadJson("ru", Ru);
        LoadJson("en-US", EnUs);
        LoadJson("en-GB", EnGb);
        LoadJson("zh", Zh);
        BuildReverseTextAliases();
    }

    private static void BuildReverseTextAliases()
    {
        AddReverseAliases(EnUs);
        AddReverseAliases(EnGb);
    }

    private static void AddReverseAliases(IReadOnlyDictionary<string, string> english)
    {
        foreach ((string source, string text) in english.ToArray())
        {
            if (!source.Any(c => c is >= '\u0400' and <= '\u04ff') || string.IsNullOrWhiteSpace(text)) continue;
            Ru.TryAdd(text, source);
            if (Zh.TryGetValue(source, out string? chinese)) Zh.TryAdd(text, chinese);
        }
    }

    private static void LoadJson(string name, Dictionary<string, string> target)
    {
        try
        {
            string path = Path.Combine(AppContext.BaseDirectory, "Localization", name + ".json");
            if (!File.Exists(path)) return;
            Dictionary<string, string>? loaded = JsonSerializer.Deserialize<Dictionary<string, string>>(File.ReadAllText(path));
            if (loaded is null) return;

            Dictionary<string, string>? fallback = name switch
            {
                "en-US" or "en-GB" => LooseEn,
                "zh" => LooseZh,
                _ => null,
            };
            Dictionary<string, string>? rewrites = name switch
            {
                "en-US" => SystemRewriteEnUs,
                "en-GB" => SystemRewriteEnGb,
                "zh" => SystemRewriteZh,
                _ => null,
            };

            foreach ((string key, string value) in loaded)
            {
                const string fallbackPrefix = "@fallback:";
                if (key.StartsWith(fallbackPrefix, StringComparison.Ordinal))
                {
                    fallback?.TryAdd(key[fallbackPrefix.Length..], value);
                    continue;
                }

                const string rewritePrefix = "@system-rewrite:";
                if (key.StartsWith(rewritePrefix, StringComparison.Ordinal))
                {
                    rewrites?.TryAdd(key[rewritePrefix.Length..], value);
                    continue;
                }

                target[key] = value;
            }
        }
        catch
        {
            // A missing or malformed optional language catalog falls back to source text.
        }
    }

    public static string Language => Volatile.Read(ref _language);

    public static void SetLanguage(string language)
    {
        ArgumentException.ThrowIfNullOrWhiteSpace(language);
        Volatile.Write(ref _language, language);
    }

    /// <summary>Returns the catalog for a language code.</summary>
    private static IReadOnlyDictionary<string, string> MapFor(string language) => language switch
    {
        "ru" or "ru-RU" => Ru,
        "zh-CN" => Zh,
        "en-GB" => EnGb,
        _ => EnUs,
    };

    /// <summary>Gets a translated value by a stable semantic key.</summary>
    public static string Get(string key, string? language = null)
    {
        string lang = language ?? _language;
        IReadOnlyDictionary<string, string> map = MapFor(lang);
        return map.TryGetValue(key, out string? value) ? value : key;
    }

    /// <summary>Formats a translated value by a stable semantic key.</summary>
    public static string Format(string key, string? language = null, params object[] args)
    {
        return string.Format(FormatCulture(language ?? _language), Get(key, language), args);
    }

    public static string T(string source, string? language = null)
    {
        string lang = language ?? _language;
        return TranslateText(source, MapFor(lang));
    }

    public static string SystemValue(string value, string? language = null)
    {
        string lang = language ?? _language;
        if (lang is "ru" or "ru-RU" || string.IsNullOrEmpty(value)) return value;

        IReadOnlyDictionary<string, string> rewrites = lang switch
        {
            "zh-CN" => SystemRewriteZh,
            "en-GB" => SystemRewriteEnGb,
            _ => SystemRewriteEnUs,
        };
        string result = T(value, lang);
        foreach ((string source, string replacement) in rewrites.OrderByDescending(static pair => pair.Key.Length))
            result = result.Replace(source, replacement, StringComparison.Ordinal);

        return result;
    }

    public static string StressText(string key, string source)
    {
        string translated = T(source);
        if (_language is "ru" or "ru-RU" || !translated.Any(c => c is >= '\u0400' and <= '\u04ff'))
            return translated;

        string id = key.Replace("stress.", string.Empty, StringComparison.Ordinal)
            .Replace(".name", string.Empty, StringComparison.Ordinal)
            .Replace(".description", string.Empty, StringComparison.Ordinal);
        string readable = string.Join(" ", id.Split('.', StringSplitOptions.RemoveEmptyEntries)
            .Select(static part => part.Length == 0 ? part : char.ToUpperInvariant(part[0]) + part[1..]));
        string templateKey = key.EndsWith(".description", StringComparison.Ordinal)
            ? LocalizationKeys.StressDescriptionFallback
            : LocalizationKeys.StressNameFallback;
        return Format(templateKey, _language, readable);
    }
    public static string Interval(int milliseconds, string? language = null)
    {
        string lang = language ?? _language;
        string value = (milliseconds / 1000d).ToString("0.#", FormatCulture(lang));
        return Format(LocalizationKeys.IntervalSeconds, lang, value);
    }
    public static string FormatNumber(double value, string? language = null, string format = "0.#") => value.ToString(format, FormatCulture(language ?? _language));
    public static string FormatTemperature(double value, string? language = null) =>
        Format(LocalizationKeys.TemperatureDisplay, language, FormatNumber(value, language));
    public static string FormatDateTime(DateTime value, string? language = null)
    {
        string lang = language ?? _language;
        string pattern = Get(LocalizationKeys.DateTimeFormat, lang);
        return value.ToString(pattern, FormatCulture(lang));
    }
    private static CultureInfo FormatCulture(string language) => language == "en-US" ? CultureInfo.GetCultureInfo("en-US") : language == "en-GB" ? CultureInfo.GetCultureInfo("en-GB") : language == "zh-CN" ? CultureInfo.GetCultureInfo("zh-CN") : CultureInfo.GetCultureInfo("ru-RU");
    public static string Shown(int shown, int total, int withData)
    {
        string key = _language switch
        {
            "zh-CN" => LocalizationKeys.SensorCountChinese,
            "ru" or "ru-RU" => RussianPluralKey(shown),
            _ => LocalizationKeys.SensorCountDefault,
        };
        return Format(key, _language, shown, withData);
    }

    private static string RussianPluralKey(int value)
    {
        int n = Math.Abs(value) % 100;
        int last = n % 10;
        if (n is >= 11 and <= 14) return LocalizationKeys.SensorCountMany;
        return last switch
        {
            1 => LocalizationKeys.SensorCountOne,
            >= 2 and <= 4 => LocalizationKeys.SensorCountFew,
            _ => LocalizationKeys.SensorCountMany,
        };
    }

    public static string ChartSelected(string hardware, string type, string sensor) =>
        Format(LocalizationKeys.SensorChartSelected, _language, hardware, T(type, _language), sensor);

    public static void Apply(DependencyObject root, string language)
    {
        ArgumentNullException.ThrowIfNull(root);
        ArgumentException.ThrowIfNullOrWhiteSpace(language);

        SetLanguage(language);
        IReadOnlyDictionary<string, string>? map = MapFor(language);
        Visit(root, map, new HashSet<DependencyObject>());

        if (!RefreshTimers.TryGetValue(root, out _))
        {
            RefreshState state = new(root);
            DispatcherTimer timer = new(TimeSpan.FromMilliseconds(500), DispatcherPriority.Background, (_, _) =>
            {
                if (!state.Root.TryGetTarget(out DependencyObject? current) ||
                    current is DispatcherObject { Dispatcher.HasShutdownStarted: true })
                {
                    StopRefresh(state, current);
                    return;
                }

                IReadOnlyDictionary<string, string>? currentMap = MapFor(Language);
                Visit(current, currentMap, new HashSet<DependencyObject>());
            }, root.Dispatcher);
            state.Timer = timer;
            RefreshTimers.Add(root, state);
            timer.Start();
        }
    }

    /// <summary>Останавливает фоновое обновление локализации для закрываемого корня.</summary>
    public static void Release(DependencyObject root)
    {
        if (RefreshTimers.TryGetValue(root, out RefreshState? state))
        {
            StopRefresh(state, root);
        }
    }

    private static void StopRefresh(RefreshState state, DependencyObject? root)
    {
        state.Timer?.Stop();
        state.Timer = null;
        if (root is not null)
            RefreshTimers.Remove(root);
    }
    private static void Visit(DependencyObject node, IReadOnlyDictionary<string,string>? map, HashSet<DependencyObject> visited)
    {
        if (!visited.Add(node) || node is ComboBox { Name: "LanguageBox" or "ThemeBox" }) return;
        if (node is TextBlock text && !BindingOperations.IsDataBound(text, TextBlock.TextProperty))
            text.Text = Translate(text, text.Text, map);
        if (node is ContentControl content && content.Content is string value &&
            !BindingOperations.IsDataBound(content, ContentControl.ContentProperty))
            content.Content = Translate(content, value, map);
        if (node is HeaderedContentControl header && header.Header is string headerValue &&
            !BindingOperations.IsDataBound(header, HeaderedContentControl.HeaderProperty))
            header.Header = Translate(header, headerValue, map);
        if (node is DataGrid grid && map is not null) foreach (DataGridColumn column in grid.Columns) if (column.Header is string columnHeader) column.Header = TranslateText(columnHeader, map);
        if (node is ComboBox box)
        {
            foreach (object item in box.Items)
                if (item is DependencyObject child) Visit(child, map, visited);
        }
        foreach (object child in LogicalTreeHelper.GetChildren(node)) if (child is DependencyObject d) Visit(d, map, visited);
        if (node is Visual or Visual3D) for (int i = 0; i < VisualTreeHelper.GetChildrenCount(node); i++) Visit(VisualTreeHelper.GetChild(node, i), map, visited);
    }
    private static string Translate(DependencyObject node, string value, IReadOnlyDictionary<string,string>? map)
    {
        OriginalText stored = Originals.GetValue(node, _ => new OriginalText(value));
        string original;
        if (stored.HasApplied && string.Equals(value, stored.LastApplied, StringComparison.Ordinal))
        {
            original = stored.Value;
        }
        else
        {
            // A dynamic value (for example the monitoring footer) may change
            // after the view was first localized. Treat that new value as the
            // source instead of restoring the text that happened to be there
            // during initialization.
            original = CanonicalSource(value, value);
            stored.Value = original;
        }

        string translated = map is null ? original : TranslateText(original, map);
        stored.LastApplied = translated;
        stored.HasApplied = true;
        return translated;
    }

    private static string CanonicalSource(string current, string stored)
    {
        if (current.Any(c => c is >= '\u0400' and <= '\u04ff')) return current;
        foreach (var pair in EnUs) if (pair.Value == current) return pair.Key;
        foreach (var pair in EnGb) if (pair.Value == current) return pair.Key;
        foreach (var pair in Zh) if (pair.Value == current) return pair.Key;
        return stored;
    }

    private static string TranslateText(string value, IReadOnlyDictionary<string, string> map)
    {
        if (map.TryGetValue(value, out string? exact)) return exact;
        if (string.IsNullOrWhiteSpace(value) || !value.Any(c => c is >= '\u0400' and <= '\u04ff')) return value;

        // Translate the longest known phrases first. This keeps labels embedded in
        // descriptions localizable without adding another hardcoded UI branch.
        string result = value;
        foreach (var pair in map.OrderByDescending(p => p.Key.Length))
        {
            if (pair.Key.Length < 2 || !result.Contains(pair.Key, StringComparison.Ordinal)) continue;
            result = result.Replace(pair.Key, pair.Value, StringComparison.Ordinal);
        }

        // Finally translate individual Russian words from the shared fallback map.
        // New UI text should still be added to the JSON files; this fallback prevents
        // one missed compound label from leaving Cyrillic fragments on screen.
        // The Russian map is the source language: word substitution there would turn
        // Russian statuses into mixed English/Russian text.
        IReadOnlyDictionary<string, string>? fallback =
            ReferenceEquals(map, Zh) ? LooseZh : ReferenceEquals(map, Ru) ? null : LooseEn;
        if (fallback is null) return result;
        return System.Text.RegularExpressions.Regex.Replace(result, "[А-Яа-яЁё]+", match =>
            fallback.TryGetValue(match.Value, out string? translated) ? translated : match.Value);
    }
}
