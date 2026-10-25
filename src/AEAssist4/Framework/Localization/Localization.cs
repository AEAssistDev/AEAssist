using System.Reflection;
using System.Text.Json;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;

namespace AEAssist4.Framework.Localization;

// i18n 本地化服务实现。
[Service(typeof(ILocalization))]
internal sealed class LocalizationService : ILocalization, IDisposable
{
    private readonly IDalamudHost _host;
    private readonly FrameworkDispatcher _dispatcher;
    // 两个字典整体换新、从不就地改（`Load`/`RebuildOverlay` 都是先建好再整体赋值），所以跨线程
    // 读到的永远是某个完整版本。`_externalSources` 不一样：它是就地增删的 Dictionary，必须和
    // 重建在同一线程上——那由 `OnLanguageChanged` 投递到框架线程保证。
    private Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Assembly> _externalSources = new(StringComparer.Ordinal);
    private Dictionary<string, string> _overlay = new(StringComparer.Ordinal);

    public string CurrentLanguage { get; private set; } = string.Empty;

    public event Action? LanguageChanged;

    public LocalizationService(IDalamudHost host, FrameworkDispatcher dispatcher)
    {
        _host = host;
        _dispatcher = dispatcher;
        _host.PluginInterface.LanguageChanged += OnLanguageChanged;
        // 构造发生在框架线程上（DI 解析），这次直接同步加载。
        Load(_host.PluginInterface.UiLanguage);
    }

    public string Translate(string key, params object?[] args)
    {
        var value = _strings.GetValueOrDefault(key) ?? _overlay.GetValueOrDefault(key, key);
        // 有参数时模板走 `string.Format`：**模板**里的花括号是格式位，写坏了会当场抛 `FormatException`
        // ——而调用点大多在 ImGui 绘制路径（框架线程）上，等于把窗口画炸。模板是 loc 表里那条文案
        // （查不到 key 时就是 key 本身），ACR 包自带表里的归作者，所以这条约束落在"模板"这一侧。
        // 参数不一样：它是逐字插入的，值里带 `{` 不会出事（实测 `string.Format("{0}", "{")` 原样
        // 返回 `{`），别把同一条约束写成对参数的要求。
        return args.Length > 0 ? string.Format(value, args) : value;
    }

    public void RegisterTranslations(string sourceId, Assembly assembly)
    {
        ArgumentNullException.ThrowIfNull(sourceId);
        ArgumentNullException.ThrowIfNull(assembly);
        _externalSources[sourceId] = assembly;
        RebuildOverlay();
    }

    public void UnregisterTranslations(string sourceId)
    {
        if (_externalSources.Remove(sourceId))
            RebuildOverlay();
    }

    // Dalamud 在它自己的线程上回调本方法。重建必须挪到框架线程：`RebuildOverlay` 枚举
    // `_externalSources`，而它由 `RegisterTranslations`/`UnregisterTranslations` 在框架线程上
    // 就地增删（ACR 包加载/卸载）。两个线程同时碰一个 Dictionary，坏起来是索引错乱而不是抛异常，
    // 单元测试也测不到。投递过去之后，三个写点（构造、插件翻译注册、语言切换）就都在同一线程上了。
    private void OnLanguageChanged(string lang)
    {
        _dispatcher.Post(() =>
        {
            Load(lang);
            CoreLogger.Info($"Localization switched to {lang}");
        });
    }

    private void Load(string lang)
    {
        CurrentLanguage = lang;
        var asm = typeof(LocalizationService).Assembly;
        _strings = LoadResource(asm, ResolveFileName(lang))
                   ?? LoadResource(asm, "en.json")
                   ?? new Dictionary<string, string>(StringComparer.Ordinal);
        RebuildOverlay();
        LanguageChanged?.Invoke();
    }

    // 外部源翻译在语言切换后也需要按新语言重新扫描。
    private void RebuildOverlay()
    {
        var merged = new Dictionary<string, string>(StringComparer.Ordinal);
        // 按 sourceId 遍历而不是取 `.Values`：坏文案的 Warning 要能点名是哪个包（作者靠它定位文件）。
        foreach (var source in _externalSources)
        {
            var loaded = LoadExternalResource(source.Key, source.Value, ResolveFileName(CurrentLanguage))
                         ?? LoadExternalResource(source.Key, source.Value, "en.json");
            if (loaded is null) continue;
            foreach (var pair in loaded)
                merged[pair.Key] = pair.Value;
        }
        _overlay = merged;
    }

    private static string ResolveFileName(string lang) =>
        lang.StartsWith("zh", StringComparison.OrdinalIgnoreCase) ? "zh-cn.json" : $"{lang}.json";

    private static Dictionary<string, string>? LoadResource(Assembly asm, string file)
    {
        var resourceName = ResourcePaths.LocPrefix + file;
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream == null) return null;

        // 内置表坏了由调用方接着回退（`Load` 用 `??` 串着：当前语言 → en.json → 空表），不是让整个
        // i18n 起不来。这里只说"这份表没生效"——`file` 本身就是 en.json 时"回退到 en.json"是句假话，
        // 而回退链的下一档是什么归调用方。
        var table = TryReadTable(stream, out var failure);
        if (failure is not null)
            CoreLogger.Warning($"Built-in localization table {resourceName} could not be read; its entries do not take effect. {failure}");
        return table;
    }

    // 扫描外部程序集内嵌资源中匹配 .loc.{file} 结尾的资源。
    private static Dictionary<string, string>? LoadExternalResource(string sourceId, Assembly asm, string file)
    {
        var resourceName = asm.GetManifestResourceNames()
            .FirstOrDefault(n => n.EndsWith($".loc.{file}", StringComparison.OrdinalIgnoreCase));
        if (resourceName is null) return null;
        using var stream = asm.GetManifestResourceStream(resourceName);
        if (stream is null) return null;

        // 坏掉的那一份只是"这份文件的文案没生效"，不是"包加载失败"——但必须留一条 Warning 点名
        // 是哪份资源、哪个包。静默跳过会让作者只看到界面上的裸 key，永远不知道是自己的 JSON 写坏了；
        // 而抛出去会一路掀翻包的加载与卸载（`UnregisterTranslations` 会重扫所有外部源）。
        var table = TryReadTable(stream, out var failure);
        if (failure is not null)
            CoreLogger.Warning($"ACR package {sourceId}: localization resource {resourceName} was skipped, its entries do not take effect. {failure}");
        return table;
    }

    // 解析一份 loc 表：拿不到表就返回 null 并带出失败原因，由调用点按自己的上下文（内置表 / 哪个包）
    // 写 Warning。两类失败是同一个意思——"这份文件里的文案一条都用不上"：
    //   - `JsonException`：文件不是合法 JSON（作者手写时漏了逗号或花括号）；
    //   - `InvalidOperationException`：是合法 JSON，但不是扁平字符串表（根不是对象，或某个值是对象/数组）。
    // 第二种不接住的话同样会掀翻卸载路径，所以它跟坏 JSON 同等对待。
    private static Dictionary<string, string>? TryReadTable(Stream stream, out Exception? failure)
    {
        failure = null;
        try
        {
            using var doc = JsonDocument.Parse(stream);
            var dict = new Dictionary<string, string>(StringComparer.Ordinal);
            foreach (var prop in doc.RootElement.EnumerateObject())
                dict[prop.Name] = prop.Value.GetString() ?? prop.Name;
            return dict;
        }
        catch (Exception exception) when (exception is JsonException or InvalidOperationException)
        {
            failure = exception;
            return null;
        }
    }

    public void Dispose()
    {
        _host.PluginInterface.LanguageChanged -= OnLanguageChanged;
    }
}
