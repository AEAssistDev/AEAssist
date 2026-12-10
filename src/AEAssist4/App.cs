using System.Linq;
using AEAssist4.Config;
using AEAssist4.Framework.Lifecycle;
using AEAssist4.Framework.Localization;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.Services;
using Dalamud.Plugin.Services;
using Microsoft.Extensions.DependencyInjection;

namespace AEAssist4;

// 全局静态门面：持有 IServiceProvider，提供 Resolve/GetServices/Loc，并作为唯一的 IFramework.Update 入口。
public static class App
{
    private static IFrameworkUpdate[]? _updates;
    private static IServiceProvider? _services;
    private static ILocalization? _localization;

    public static IServiceProvider Services =>
        _services ?? throw new InvalidOperationException("App not initialized. Call App.Initialize() first.");

    public static T? GetService<T>() => _services == null ? default : _services.GetService<T>();

    public static IEnumerable<T> GetServices<T>() =>
        _services == null ? Enumerable.Empty<T>() : _services.GetServices<T>();

    // 热路径糖方法：缓存 ILocalization 引用，避免每帧 resolve。
    public static string Loc(string key, params object?[] args) =>
        (_localization ??= Resolve<ILocalization>()).Translate(key, args);

    // 日志目录（`{baseDir}/Log`）。发现文件与调试端点的 `runtime` section 都读它。
    // 暴露出来的理由与 `IDebugRpcPaths` 那处一样：**DI 解析不了 `string`**，需要它的服务只能从这里拿，
    // 别各自拼一遍路径——两处算同一条路径迟早会有一处先变。
    public static string LogDirectory { get; private set; } = string.Empty;

    // 构建根目录：宿主交给 Core 的那一份输出目录（`Output/Debug` 与 `Output/Release` 各一个）。
    // `Output/Debug/Log` 与 `Output/Release/Log` 是两条同时存在的路径，"日志在哪"单独一个值答不了
    // "现在跑的是哪一份构建"，`runtime` section 要靠这两个值把这个歧义一次答掉。
    // 与 `LogDirectory` 同源——都是 `Initialize` 收到的那一个入参，别各自去猜 `AppContext.BaseDirectory`。
    public static string BaseDirectory { get; private set; } = string.Empty;

    // Core 程序集所在目录（如 `.../Core`、旧布局 `.../AEAssist4` 或模拟器目录）。
    public static string CoreDirectory { get; private set; } = string.Empty;

    // 只读静态资源目录（如 `.../Resources` 或 `.../Core/Resources`）。
    public static string ResourcesDirectory { get; private set; } = string.Empty;

    // 时间轴工具与技能包目录（如 `.../TimelineSkills`）。
    public static string TimelineSkillsDirectory { get; private set; } = string.Empty;

    // 运行时时间轴根目录（如 `.../Timelines`）。
    public static string TimelinesDirectory { get; private set; } = string.Empty;

    public static T Resolve<T>() where T : notnull =>
        _services == null
            ? throw new InvalidOperationException("App not initialized. Call App.Initialize() first.")
            : _services.GetRequiredService<T>();

    internal static void Initialize(
        IServiceProvider services,
        string baseDirectory,
        string? logDirectory = null,
        string? coreDirectory = null,
        string? resourcesDirectory = null,
        string? timelineSkillsDirectory = null,
        string? timelinesDirectory = null)
    {
        _services = services;

        BaseDirectory = baseDirectory;
        CoreDirectory = string.IsNullOrWhiteSpace(coreDirectory) ? baseDirectory : coreDirectory;
        ResourcesDirectory = string.IsNullOrWhiteSpace(resourcesDirectory)
            ? Path.Combine(baseDirectory, "Resources")
            : resourcesDirectory;
        TimelineSkillsDirectory = string.IsNullOrWhiteSpace(timelineSkillsDirectory)
            ? Path.Combine(baseDirectory, "TimelineSkills")
            : timelineSkillsDirectory;
        TimelinesDirectory = string.IsNullOrWhiteSpace(timelinesDirectory)
            ? Path.Combine(baseDirectory, "Timelines")
            : timelinesDirectory;

        // 开发布局把日志集中到 `Output/<配置>/Log/<角色>/`（宿主与模拟器各一份，避免两个进程写同一份文件）；
        // 真机布局仍落在插件目录下的 `Log`。具体路径由启动链算好传进来，`App` 不猜自己跑在哪。
        var logDir = logDirectory ?? Path.Combine(baseDirectory, "Log");
        LogDirectory = logDir;
        CoreLogger.Initialize(logDir);
        CoreLogger.SetDalamudLog(services.GetRequiredService<IPluginLog>());
        // 详细日志是持久化设置：上次开着，这次启动就得接着开——不然用户会遇到
        // "我明明勾了，重启之后日志里的 Debug 细节又没了"。
        if (services.GetRequiredService<Configuration>().CombatRoutine.VerboseLog)
            CoreLogger.SetMinimumLevel(LogLevel.Debug);
        CoreLogger.Info($"CoreLogger initialized at {logDir}");

        // 框架线程调度器：显式标记“当前线程就是框架线程”，Post / SwitchToFrameworkThread 才有目标。
        // 刻意不安装任何 SynchronizationContext——不再有 ambient 上下文可被 await 捕获，
        // 也就不会出现“续体等着被排空、排空线程却正阻塞在同步等待上”的死锁。
        services.GetRequiredService<FrameworkDispatcher>().MarkFrameworkThread();
        CoreLogger.Info("FrameworkDispatcher framework thread marked");

        // 收集所有 IFrameworkUpdate，按 Priority 排序（启动时读一次，缓存），每帧按序调用。
        _updates = CollectUpdates(
            services.GetServices<IFrameworkUpdate>(),
            services.GetServices<IFrameworkUpdateSuppression>());

        // 唯一的 IFramework.Update 入口。
        services.GetRequiredService<IFramework>().Update += OnFrameworkUpdate;
    }

    // Priority：越小越先执行。
    private static int GetUpdatePriority(IFrameworkUpdate update) => update.Priority;

    // 每帧服务的收集：剔除环境声明排除的那些，再按 Priority 排序。
    //
    // 剔除发生在**收集**这一步而不是注册那一步，因为"按描述符认出是哪个实现"这条路走不通：
    // 生成器为了让接口与具体类型解析到同一个实例，一律发"工厂解析已注册单例"的形式，而带工厂的
    // 描述符**不记录实现类型**（`UpdatePipelineTests` 里记着这条）。要认出哪一条描述符是某个类型，
    // 只能先把实例解析出来看它是什么类型，而试解析会触发构造函数副作用（`ModuleManager` 订阅
    // `IChatGui.ChatMessage`、`FrameworkDispatcher` 记框架线程 id），凭空多出一次订阅。
    // 而 `GetServices<IFrameworkUpdate>()` 本来就要构造全部实例，在这之后过滤不引入第二次构造。
    //
    // 抽成独立方法是为了能直接断言"排除生效且只排除它、顺序不变"——`App` 是静态门面，
    // 为测试把它 Initialize 起来会污染全局状态（订阅 `IFramework.Update`、装 `CoreLogger`）。
    public static IFrameworkUpdate[] CollectUpdates(
        IEnumerable<IFrameworkUpdate> updates,
        IEnumerable<IFrameworkUpdateSuppression> suppressions)
    {
        var suppressed = suppressions.Select(suppression => suppression.ServiceType).ToHashSet();

        return updates
            .Where(update => !suppressed.Contains(update.GetType()))
            .OrderBy(GetUpdatePriority)
            .ToArray();
    }

    // 逐项派发，并把每一项的异常隔离在它自己身上：一个服务抛异常不许带走本帧其余工作。
    // 与 `FrameworkDispatcher.OnFrameworkUpdate` 排空投递队列时同一口径——那边的注释记的就是
    // 同一个后果（"它会冒泡出 App.OnFrameworkUpdate，导致同帧所有后续 IFrameworkUpdate 被跳过"），
    // 这个循环同样必须隔离。
    //
    // 失败交给 onFailure 而不是在这里直接写日志：这个方法负责"跑一遍并隔离失败"，"怎么记录"是调用方的事。
    // 分开之后"失败带得出是哪个服务"这条可以直接断言，不必造一个捕获 IPluginLog 的假实现。
    internal static void RunUpdates(IFrameworkUpdate[] updates, Action<IFrameworkUpdate, Exception> onFailure)
    {
        foreach (var update in updates)
        {
            try
            {
                update.OnFrameworkUpdate();
            }
            catch (Exception exception)
            {
                onFailure(update, exception);
            }
        }
    }

    internal static void Shutdown()
    {
        var services = _services;
        _updates = null;
        _localization = null;

        // 调度器无需卸载：它没有装载任何线程状态，标记的线程 id 随进程内的 Shutdown 一起失效。
        try
        {
            if (services is not null)
            {
                try
                {
                    if (services.GetService<IFramework>() is { } framework)
                        framework.Update -= OnFrameworkUpdate;
                }
                catch (Exception exception)
                {
                    CoreLogger.Warning($"Failed to detach IFramework.Update during shutdown: {exception.Message}");
                }

                // 释放容器：单例（TimerManager / WebServer / RotationManager 等）按注册逆序 Dispose（均为幂等）。
                // 放在 CoreLogger.Shutdown() 之前，确保释放期间产生的日志仍可正常落盘。
                try
                {
                    if (services is IDisposable disposableProvider)
                        disposableProvider.Dispose();
                }
                catch (Exception exception)
                {
                    CoreLogger.Warning($"Failed to dispose service provider during shutdown: {exception.Message}");
                }
            }
        }
        finally
        {
            _services = null;
            CoreLogger.Shutdown();
        }
    }

    private static void OnFrameworkUpdate(IFramework framework)
    {
        if (_updates == null) return;
        RunUpdates(_updates, static (update, exception) =>
            CoreLogger.Error($"Framework update {update.GetType().Name} threw: {exception}"));
    }
}
