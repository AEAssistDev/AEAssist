using Dalamud.Interface;
using Dalamud.Interface.Windowing;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using AEAssist4.CombatRoutine;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Di;
using AEAssist4.Framework.Diagnostics;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.Framework.Windows;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4;

// Core 入口点：两个 Initialize 重载（Loader 反射路径由 Dalamud 服务构造，Simulator 路径预注册服务集合），
// 完成模块注册、窗口注册与生命周期绑定。
public class CoreEntry : IDisposable
{
    private readonly IWindowHost _windowHost;
    private readonly MainWindow _mainWindow;
    private readonly RotationOverlayRenderer _overlayRenderer;
    private readonly IUiBuilder _uiBuilder;
    private readonly IWorldProbe? _worldProbe;
    private readonly OnlineDataCenter? _onlineData;
    private readonly EnemyAoeRecorder? _aoeRecorder;
    private bool _disposed;

    private CoreEntry(IServiceProvider provider, bool startOnlineData)
    {
        var pluginInterface = provider.GetRequiredService<IDalamudPluginInterface>();
        var baseDir = pluginInterface.AssemblyLocation.Directory?.FullName
            ?? Path.GetDirectoryName(typeof(CoreEntry).Assembly.Location)!;

        // 模块统一从容器收集（各 IModuleStartup / [Module] 已注册自身为 IModule）。
        var moduleManager = provider.GetRequiredService<ModuleManager>();
        foreach (var module in provider.GetServices<IModule>())
            moduleManager.Register(module);
        moduleManager.Initialize();

        // 日志根：开发布局（`Output/<配置>/<角色>/`）集中到 `Output/<配置>/Log/<角色>/`，宿主与模拟器各一份；
        // 真机布局（`...\plugin\AEAssist4`）保持插件目录下的 `Log`。角色名就是输出目录名。
        var parent = Directory.GetParent(baseDir);
        var logDir = parent is not null && parent.Name is "Debug" or "Release" or "Experimental"
            ? Path.Combine(parent.FullName, "Log", new DirectoryInfo(baseDir).Name)
            : Path.Combine(baseDir, "Log");

        App.Initialize(provider, baseDir, logDir);

        // 职业包：在第一次发布帧之前扫一遍 ACR 目录。宿主不知道有哪些职业，包由目录里的契约决定；
        // 没有包也不报错（ACR 目录还没构建时，靠包提供内容的职业只是缺内容）。
        try
        {
            var acrRoot = RotationManager.ResolveAcrRootDirectory(pluginInterface);
            var packs = JobPackCatalog.RegisterFromDirectory(acrRoot, message => CoreLogger.Warning(message));
            if (packs > 0)
                CoreLogger.Info($"Registered {packs} job pack(s) from {acrRoot}");
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Job pack catalog failed: {exception.Message}");
        }

        // 世界探针：摘要要在日志 sink 关掉之前写出去，所以这里先解析出来、`Dispose` 里显式 Flush。
        // 容器自身的 Dispose 发生在 `App.Shutdown()`（关日志）之后，那时再写就静默丢了。
        _worldProbe = provider.GetService<IWorldProbe>();
        // 生成器扫不到 `[Service]` 时不会报错，钩子为空、探针静静不注册——那会让"日志里没有 WORLD 行"
        // 和"这版根本没编进探针"长得一模一样。显式留一条 WRN，把这两种情况分开。
        if (_worldProbe is null)
            CoreLogger.Warning("World probe is not registered; no WORLD diagnostics will be written.");

        // 调试 RPC：默认关着，配置里开着才起。**连 resolve 带 Start 一起包在 try/catch 里**——
        // 这条是引导路径，任何异常穿出去在 Loader 路径上都是**插件加载失败**。
        // `DebugRpcServer.Start()` 自己也不抛（绑不上只写状态并打一条 Error），这里是最后一道兜底。
        try
        {
            var debugRpc = provider.GetRequiredService<DebugRpcServer>();
            if (provider.GetRequiredService<Configuration>().DebugRpc.Enabled)
                debugRpc.Start();
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"Debug RPC could not be initialized: {exception.Message}");
        }

        // 窗口壳的宿主是一层可替换的服务（`IWindowHost`）：生产实现包住 Dalamud 的 `WindowSystem`，
        // 模拟环境换成能跑的那一份（`WindowSystem.Draw()` 在 Dalamud 进程之外永久阻塞，理由见那个接口）。
        // 注册窗口这一动作仍然只在这里做一次——换宿主不该换掉"有哪些窗口"。
        _windowHost = provider.GetRequiredService<IWindowHost>();
        _mainWindow = provider.GetRequiredService<MainWindow>();
        _windowHost.Add(_mainWindow);
        // 设置窗口也要注册：只把 IsOpen 置位而不注册， Dalamud 的"打开设置"按钮点了不会有任何反应。
        _windowHost.Add(provider.GetRequiredService<ConfigWindow>());

        // 战斗浮层不是窗口：它的窗格数量是运行期数据（作者声明几个就画几个），所以它是一段
        // 订阅在 `IUiBuilder.Draw` 上的渲染器（`Framework/Windows/RotationOverlayRenderer.cs`）。
        // 与窗口宿主并列订阅：两个互不依赖，顺序无关。
        _overlayRenderer = provider.GetRequiredService<RotationOverlayRenderer>();

        _uiBuilder = provider.GetRequiredService<IUiBuilder>();
        _uiBuilder.Draw += _windowHost.Draw;
        _uiBuilder.Draw += _overlayRenderer.Draw;
        _uiBuilder.OpenConfigUi += OpenConfigUi;
        _uiBuilder.OpenMainUi += OpenMainUi;

        // 加载后自动打开主窗口，不需要用户手动去找入口。
        _mainWindow.IsOpen = true;

        // 模拟器使用固定战斗输入；线上刷新只随实际插件实例启动。
        if (startOnlineData)
        {
            _onlineData = provider.GetRequiredService<OnlineDataCenter>();
            _onlineData.Start();
            _aoeRecorder = provider.GetRequiredService<EnemyAoeRecorder>();
            _ = _aoeRecorder.Start();
        }

        CoreLogger.Info($"AEAssist4 initialized: {pluginInterface.Manifest.Name}, logDir: {baseDir}, buildUtc: {DescribeBuildUtc(baseDir, pluginInterface.AssemblyLocation?.FullName)}");
    }

    // Loader 反射路径：入口签名仅含 Dalamud/BCL 类型（Loader 不引用 Core）。
    // Core 内部据此组装 IDalamudHost，再构建完整容器（含 MemApi 真实适配器）。
    public static IDisposable Initialize(
        IDalamudPluginInterface pluginInterface,
        ICommandManager commandManager,
        IFramework framework,
        IClientState clientState,
        IPlayerState playerState,
        IDataManager dataManager,
        ITextureProvider textureProvider,
        IPluginLog log,
        IObjectTable objectTable,
        IPartyList partyList,
        ITargetManager targetManager,
        ICondition condition,
        IJobGauges jobGauges,
        IChatGui chatGui,
        IToastGui toastGui,
        IBuddyList buddyList,
        IKeyState keyState,
        IGameInteropProvider gameInteropProvider,
        IDutyState dutyState)
    {
        var host = new DalamudServiceHost(pluginInterface, commandManager, framework,
            clientState, playerState, dataManager, textureProvider, log,
            objectTable, partyList, targetManager, condition, jobGauges,
            chatGui, toastGui, buddyList, keyState, gameInteropProvider, dutyState);
        var provider = ServiceRegistrar.Build(host);
        return new CoreEntry(provider, startOnlineData: true);
    }

    // Simulator 路径：宿主已预注册 IDalamudHost 到 collection。
    // Core 先注册全部默认服务，再执行 overrides 回调（Simulator 替换 Mock），最后 Build。
    public static IDisposable Initialize(IServiceCollection services, Action<IServiceCollection>? overrides = null)
    {
        ServiceRegistrar.Register(services);
        overrides?.Invoke(services);
        var provider = services.BuildServiceProvider();
        return new CoreEntry(provider, startOnlineData: false);
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;

        _uiBuilder.Draw -= _windowHost.Draw;
        _uiBuilder.Draw -= _overlayRenderer.Draw;
        _uiBuilder.OpenConfigUi -= OpenConfigUi;
        _uiBuilder.OpenMainUi -= OpenMainUi;

        _windowHost.RemoveAll();
        _aoeRecorder?.Dispose();
        _onlineData?.Dispose();

        // 探针摘要：一份会话的逐动作读数范围比逐行日志更容易对照模拟器。
        // 它自己吞异常——一个诊断旁路不许有能力挡住卸载路径。
        try
        {
            _worldProbe?.FlushSummary();
        }
        catch (Exception exception)
        {
            CoreLogger.Warning($"World probe summary failed: {exception}");
        }

        CoreLogger.Info("AEAssist4 disposed");
        App.Shutdown();
    }

    private void OpenConfigUi()
    {
        App.Resolve<ConfigWindow>().IsOpen = true;
    }

    private void OpenMainUi()
    {
        _mainWindow.IsOpen = true;
    }

    // 构建时间戳：真机上"这次跑的是哪一版"最便宜的判据。Loader 用 `LoadFromStream` 装 Core，
    // `Assembly.Location` 为空（`CoreBridge.cs:179-189`），所以按约定路径 `{baseDir}/AEAssist4/AEAssist4.dll`
    // 取 Core dll 的写入时间；拿不到再退到 Loader 自己的路径，最后才用程序集位置。
    private static string DescribeBuildUtc(string baseDir, string? loaderLocation)
    {
        try
        {
            var corePath = Path.Combine(baseDir, "AEAssist4", "AEAssist4.dll");
            var location = File.Exists(corePath)
                ? corePath
                : !string.IsNullOrEmpty(loaderLocation)
                    ? loaderLocation
                    : typeof(CoreEntry).Assembly.Location;
            return string.IsNullOrEmpty(location)
                ? "-"
                : File.GetLastWriteTimeUtc(location).ToString("O");
        }
        catch (Exception)
        {
            return "-";
        }
    }
}
