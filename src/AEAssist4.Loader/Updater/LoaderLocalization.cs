using System;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using System.Text.Json;

namespace AEAssist4.Loader.Updater;

// Loader 文案：中文只放嵌入的 `loader-loc.json`，C# 源码保持 ASCII（AEAS0001）。
internal sealed class LoaderLocalization
{
    private const string ResourceName = "AEAssist4.Loader.loc.json";

    private readonly Dictionary<string, string> _strings;
    private readonly Dictionary<string, string> _fallback;

    public LoaderLocalization(string? uiLanguage)
    {
        Language = NormalizeLanguage(uiLanguage);
        var table = LoadTable();
        _fallback = table.TryGetValue("en", out var en) ? en : [];
        _strings = table.TryGetValue(Language, out var selected) ? selected : _fallback;
    }

    public string Language { get; }

    public string Get(string key)
    {
        if (_strings.TryGetValue(key, out var value) && !string.IsNullOrEmpty(value))
            return value;

        if (_fallback.TryGetValue(key, out var fallback) && !string.IsNullOrEmpty(fallback))
            return fallback;

        return key;
    }

    public static string NormalizeLanguage(string? uiLanguage)
    {
        if (string.IsNullOrWhiteSpace(uiLanguage))
            return "en";

        return uiLanguage.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-cn" : "en";
    }

    private static Dictionary<string, Dictionary<string, string>> LoadTable()
    {
        try
        {
            using var stream = Assembly.GetExecutingAssembly().GetManifestResourceStream(ResourceName);
            if (stream is null)
                return [];

            var table = JsonSerializer.Deserialize<Dictionary<string, Dictionary<string, string>>>(
                stream,
                new JsonSerializerOptions { PropertyNameCaseInsensitive = true });

            return table is null
                ? []
                : new Dictionary<string, Dictionary<string, string>>(table, StringComparer.OrdinalIgnoreCase);
        }
        catch (Exception ex) when (ex is IOException or JsonException)
        {
            return [];
        }
    }
}
