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
    private readonly string _uiLanguage;
    private readonly MockManifest _manifest = new();

    public MockPluginInterface(IUiBuilder uiBuilder, string? configDirectory = null, string uiLanguage = "en")
    {
        UiBuilder = uiBuilder;
        _configDir = configDirectory ?? Path.Combine(Path.GetTempPath(), "AEAssist4Sim");
        Directory.CreateDirectory(_configDir);
        // 指定隔离目录时，让宿主也从这里解析 ACR，避免并行测试互相覆盖包文件。
        AssemblyLocation = new(configDirectory is null ? typeof(CoreEntry).Assembly.Location : Path.Combine(_configDir, "AEAssist4.Loader.dll"));
        _configFile = Path.Combine(_configDir, "config.json");
        _uiLanguage = string.IsNullOrWhiteSpace(uiLanguage) ? "en" : uiLanguage;
    }

    public IUiBuilder UiBuilder { get; }
    public IPluginManifest Manifest => _manifest;
    public FileInfo AssemblyLocation { get; }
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
    public string UiLanguage => _uiLanguage;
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
