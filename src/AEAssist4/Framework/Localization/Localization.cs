using System.Reflection;
using System.Text.Json;
using AEAssist4.Config;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;

namespace AEAssist4.Framework.Localization;

// i18n 本地化服务实现。
[Service(typeof(ILocalization))]
public sealed class LocalizationService : ILocalization, IDisposable
{
    private readonly IDalamudHost _host;
    private readonly FrameworkDispatcher _dispatcher;
    private readonly IClock? _clock;
    // 用户显式选择的界面语言（空串 = 跟随系统）。配置对象由组合根单例提供，这里只读不写；
    // 设置界面负责落盘后再调 `Reload()`。
    private readonly Configuration? _configuration;
    // 两个字典整体换新、从不就地改（`Load`/`RebuildOverlay` 都是先建好再整体赋值），volatile 保证跨线程
    // 发布/读取可见性。`_externalSources` 不一样：它是就地增删的 Dictionary，必须和重建在同一线程上——
    // 那由 `OnLanguageChanged` 投递到框架线程保证。
    private volatile Dictionary<string, string> _strings = new(StringComparer.Ordinal);
    private readonly Dictionary<string, Assembly> _externalSources = new(StringComparer.Ordinal);
    private volatile Dictionary<string, string> _overlay = new(StringComparer.Ordinal);
    // 坏格式模板告警的跨线程无锁限流戳（毫秒，每 5 秒最多一条，防止 ImGui 重绘刷屏）。
    private long _lastFormatWarnMs = long.MinValue;
    private const long FormatWarnIntervalMs = 5_000;

    public string CurrentLanguage { get; private set; } = string.Empty;

    public event Action? LanguageChanged;

    public LocalizationService(
        IDalamudHost host,
        FrameworkDispatcher dispatcher,
        IClock? clock = null,
        Configuration? configuration = null)
    {
        _host = host;
        _dispatcher = dispatcher;
        _clock = clock;
        _configuration = configuration;
        _host.PluginInterface.LanguageChanged += OnLanguageChanged;
        // 构造发生在框架线程上（DI 解析），所以直接同步加载。
        Load(ResolveEffectiveLanguage());
    }

    public string Translate(string key, params object?[] args)
    {
        var value = _strings.GetValueOrDefault(key) ?? _overlay.GetValueOrDefault(key, key);
        if (args.Length == 0)
            return value;

        // 模板里的花括号写坏时会抛 FormatException；捕获后退回原始文案并限流告警，避免画炸 ImGui。
        try
        {
            return string.Format(value, args);
        }
        catch (FormatException exception)
        {
            if (ShouldLogFormatWarning())
                CoreLogger.Warning($"Localization format failed for key '{key}': {exception.Message}");
            return value;
        }
    }

    private bool ShouldLogFormatWarning()
    {
        if (_clock is null)
            return Interlocked.Exchange(ref _lastFormatWarnMs, 1) == long.MinValue;

        var now = _clock.ElapsedMs;
        var previous = Volatile.Read(ref _lastFormatWarnMs);
        return (previous == long.MinValue || now - previous >= FormatWarnIntervalMs)
            && Interlocked.CompareExchange(ref _lastFormatWarnMs, now, previous) == previous;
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

    // 设置界面改完语言后调用：按当前生效语言整体重载，不必重启。
    // 日志里带外部表的份数：玩家反馈「换了语言 ACR 文案没变」时，先看这一行有没有重扫。
    public void Reload()
    {
        var language = ResolveEffectiveLanguage();
        Load(language);
        CoreLogger.Info($"Localization reloaded with '{language}'; {_externalSources.Count} external table(s) rescanned");
    }

    // 用户显式选择优先；未选择（空串）时跟随游戏客户端（Dalamud `UiLanguage`）。
    private string ResolveEffectiveLanguage()
    {
        var configured = _configuration?.UiLanguage;
        return string.IsNullOrWhiteSpace(configured) ? _host.PluginInterface.UiLanguage : configured;
    }

    // Dalamud 语言切换回调在非框架线程触发，须投递到框架线程与外部翻译表增删保持同线程。
    // 用户显式选过界面语言时不跟随：游戏语言变化不该把设置覆盖掉。
    private void OnLanguageChanged(string lang)
    {
        var configured = _configuration?.UiLanguage;
        if (!string.IsNullOrWhiteSpace(configured))
        {
            CoreLogger.Info($"Localization keeps explicit override '{configured}'; ignoring UI language change to {lang}");
            return;
        }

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

        // 读表失败只记"这份表没生效"，具体回退链由调用方通过 ?? 串接处理。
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

        // 外部翻译表损坏仅跳过该资源并记 Warning，避免影响包加载或卸载流程。
        var table = TryReadTable(stream, out var failure);
        if (failure is not null)
            CoreLogger.Warning($"ACR package {sourceId}: localization resource {resourceName} was skipped, its entries do not take effect. {failure}");
        return table;
    }

    // 解析扁平字符串 loc JSON；格式非法或非扁平对象时返回 null 并带出异常。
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
