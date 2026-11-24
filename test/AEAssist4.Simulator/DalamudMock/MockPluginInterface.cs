using System.Reflection;
using AEAssist4.Config;
using Dalamud.Configuration;
using Dalamud.Game;
using Dalamud.Game.Text;
using Dalamud.Game.Text.Sanitizer;
using Dalamud.Interface;
using Dalamud.Plugin;
using Dalamud.Plugin.Internal.Types.Manifest;
using Dalamud.Plugin.Ipc;
using Dalamud.Plugin.VersionInfo;
using Newtonsoft.Json;

namespace AEAssist4.Simulator.DalamudMock;

// IDalamudPluginInterface 的模拟实现：内存/临时目录配置、MockManifest、IPC 全部抛 NotImplementedException。
public class MockPluginInterface : IDalamudPluginInterface
{
    private IPluginConfiguration? _config;
    private readonly string _configDir;
    private readonly string _configFile;
    private readonly MockManifest _manifest = new();

    public MockPluginInterface(IUiBuilder uiBuilder, string? configDirectory = null)
    {
        UiBuilder = uiBuilder;
        _configDir = configDirectory ?? Path.Combine(Path.GetTempPath(), "AEAssist4Sim");
        Directory.CreateDirectory(_configDir);
        _configFile = Path.Combine(_configDir, "config.json");
        SeedTimeline();
    }

    // 给模拟器配置目录塞一份最小的时间轴，让 --bard-smoke 真的经过
    // ResolveActiveTimeline -> Publish -> 解释器逐帧推进这条链。
    // 内容故意"永不触发"：这个场景先证明的是加载与发布那条路是通的（引用校验要命中真实声明），
    // 派发与语义由 test/AEAssist4.CombatRoutine.Tests 的端到端测试守。
    //
    // 落盘要走暂存 + 覆盖：内容对所有宿主都一样，这一步是幂等的，但不是线程安全的——
    // xUnit 并行跑测试类时会有多个宿主同时构造，同时往同一个路径上覆盖。
    //
    // 撞上了就当作"另一个宿主刚写好同一份内容"：内容相同，谁赢都一样。两种异常都要接：
    // Windows 把这两种冲突映射成不同的托管异常——`SHARING_VIOLATION` → `IOException`，
    // `ACCESS_DENIED` → `UnauthorizedAccessException`。只接前者会在后者上炸（实测踩到过，
    // 一次全量运行里红了一条）。
    private void SeedTimeline()
    {
        var directory = Path.Combine(_configDir, "Timelines", "default");
        Directory.CreateDirectory(directory);
        var path = Path.Combine(directory, "sim-smoke.json");
        var staging = $"{path}.{Guid.NewGuid():N}.tmp";

        File.WriteAllText(staging, SimTimelineJson);
        try
        {
            File.Move(staging, path, overwrite: true);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            TryDelete(staging);
        }
    }

    private static void TryDelete(string path)
    {
        try
        {
            File.Delete(path);
        }
        catch (Exception exception) when (exception is IOException or UnauthorizedAccessException)
        {
            // 暂存文件留在临时目录里无妨，不为它让构造失败。
        }
    }

    private const string SimTimelineJson = """
        {
          "schemaVersion": 3,
          "acrId": "ai.bard",
          "variables": [],
          "root": {
            "kind": "sequence",
            "children": [
              { "kind": "wait", "condition": { "kind": "constant", "value": "False" } },
              { "kind": "action", "actions": [ { "kind": "setting", "mutationKey": "dots.off" } ] }
            ]
          }
        }
        """;

    public IUiBuilder UiBuilder { get; }
    public IPluginManifest Manifest => _manifest;
    public FileInfo AssemblyLocation => new(typeof(CoreEntry).Assembly.Location);
    public DirectoryInfo ConfigDirectory => new(_configDir);
    public FileInfo ConfigFile => new(_configFile);
    public DirectoryInfo DalamudAssetDirectory => new(Path.GetTempPath());
    public string InternalName => "AEAssist4";
    public Guid WorkingPluginId => Guid.Empty;
    public Assembly Assembly => typeof(CoreEntry).Assembly;
    public string SourceRepository => "dev";
    public bool IsDev => true;
    public bool IsDevMenuOpen => false;
    public bool IsDebugging => false;
    public bool IsTesting => false;
    public bool IsInProfile => false;
    public bool IsAutoUpdateComplete => true;
    public bool AllowSeasonalEvents => true;
    public string UiLanguage => "en";
    public PluginLoadReason Reason => PluginLoadReason.Installer;
    public DateTime LoadTime => DateTime.Now;
    public DateTime LoadTimeUTC => DateTime.UtcNow;
    public TimeSpan LoadTimeDelta => TimeSpan.Zero;
    public XivChatType GeneralChatType => XivChatType.Echo;
    public IEnumerable<IExposedPlugin> InstalledPlugins => [];
    public ISanitizer Sanitizer => new MockSanitizer();

    public event IDalamudPluginInterface.ActivePluginsChangedDelegate? ActivePluginsChanged;
    public event IDalamudPluginInterface.LanguageChangedDelegate? LanguageChanged;

    public object? GetService(Type serviceType) => null;

    public IPluginConfiguration? GetPluginConfig()
    {
        if (_config != null) return _config;
        if (File.Exists(_configFile))
        {
            try
            {
                var json = File.ReadAllText(_configFile);
                _config = JsonConvert.DeserializeObject<Configuration>(json);
            }
            catch { _config = null; }
        }
        return _config;
    }

    public void SavePluginConfig(IPluginConfiguration? currentConfig)
    {
        _config = currentConfig;
        if (currentConfig != null)
        {
            var json = JsonConvert.SerializeObject(currentConfig, Formatting.Indented);
            File.WriteAllText(_configFile, json);
        }
    }

    public string GetPluginConfigDirectory() => _configDir;
    public string GetPluginLocDirectory() => _configDir;

    public Task<PluginUpdate?> CheckForUpdateAsync() => Task.FromResult<PluginUpdate?>(null);
    public T? Create<T>(params object[] scopedObjects) where T : class => throw new NotImplementedException();
    public Task<T> CreateAsync<T>(params object[] scopedObjects) where T : class => throw new NotImplementedException();
    public bool Inject(object instance, params object[] scopedObjects) => false;
    public Task InjectAsync(object instance, params object[] scopedObjects) => Task.CompletedTask;
    public bool OpenPluginInstallerTo(Dalamud.Interface.PluginInstallerOpenKind openTo, string? searchText) => false;
    public bool OpenDalamudSettingsTo(Dalamud.Interface.SettingsOpenKind openTo, string? searchText) => false;
    public bool OpenDeveloperMenu() => false;
    public IExposedPlugin? GetPlugin(Assembly assembly) => null;
    public IExposedPlugin? GetPlugin(System.Runtime.Loader.AssemblyLoadContext context) => null;
    public IDalamudVersionInfo GetDalamudVersion() => throw new NotImplementedException();
    public T? GetData<T>(string tag) where T : class => default;
    public T GetOrCreateData<T>(string tag, Func<T> dataGenerator) where T : class => dataGenerator();
    public void RelinquishData(string tag) { }
    public bool TryGetData<T>(string tag, out T data) where T : class { data = null!; return false; }

    public ICallGateProvider<TRet> GetIpcProvider<TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, TRet> GetIpcProvider<T1, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, TRet> GetIpcProvider<T1, T2, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, T3, TRet> GetIpcProvider<T1, T2, T3, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, T3, T4, TRet> GetIpcProvider<T1, T2, T3, T4, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, T3, T4, T5, TRet> GetIpcProvider<T1, T2, T3, T4, T5, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, T3, T4, T5, T6, TRet> GetIpcProvider<T1, T2, T3, T4, T5, T6, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, T3, T4, T5, T6, T7, TRet> GetIpcProvider<T1, T2, T3, T4, T5, T6, T7, TRet>(string name) => throw new NotImplementedException();
    public ICallGateProvider<T1, T2, T3, T4, T5, T6, T7, T8, TRet> GetIpcProvider<T1, T2, T3, T4, T5, T6, T7, T8, TRet>(string name) => throw new NotImplementedException();

    public ICallGateSubscriber<TRet> GetIpcSubscriber<TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, TRet> GetIpcSubscriber<T1, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, TRet> GetIpcSubscriber<T1, T2, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, T3, TRet> GetIpcSubscriber<T1, T2, T3, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, T3, T4, TRet> GetIpcSubscriber<T1, T2, T3, T4, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, T3, T4, T5, TRet> GetIpcSubscriber<T1, T2, T3, T4, T5, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, T3, T4, T5, T6, TRet> GetIpcSubscriber<T1, T2, T3, T4, T5, T6, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, T3, T4, T5, T6, T7, TRet> GetIpcSubscriber<T1, T2, T3, T4, T5, T6, T7, TRet>(string name) => throw new NotImplementedException();
    public ICallGateSubscriber<T1, T2, T3, T4, T5, T6, T7, T8, TRet> GetIpcSubscriber<T1, T2, T3, T4, T5, T6, T7, T8, TRet>(string name) => throw new NotImplementedException();
}

// ISanitizer 的模拟实现：直接原样返回，不做净化。
public class MockSanitizer : ISanitizer
{
    public string Sanitize(string text) => text;
    public string Sanitize(string text, ClientLanguage language) => text;
    public IEnumerable<string> Sanitize(IEnumerable<string> texts) => texts;
    public IEnumerable<string> Sanitize(IEnumerable<string> texts, ClientLanguage language) => texts;
}
