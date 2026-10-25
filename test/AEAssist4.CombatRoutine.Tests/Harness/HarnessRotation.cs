using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Tests;

// 测试/基准用回调宿主：按注册表 + 可编程 resolve 委托返回结果，统计调用次数。
public sealed class HarnessRotation(IReadOnlyList<ResolverRegistration> registrations, Func<string, ResolverResult> resolve) : IRotationCallbackHost
{
    public string Name => "headless";
    public string Author => "test";
    public string Kind => "Combat";
    public IReadOnlyList<JobId> SupportedJobs => [JobId.Bard];
    public int MinLevel => 1;
    public int MaxLevel => 100;
    public IReadOnlyList<ResolverRegistration> ResolverRegistrations => registrations;
    public IReadOnlyList<PlanDefinition> Plans => [];
    public IReadOnlyList<Command> NamedCommands => [];
    public PackageSessionKey SessionKey { get; } = PackageSessionKey.Create("headless");
    public ActionCatalog ActionCatalog => ActionCatalog.Empty;
    public TimelinePublication? Timeline => null;
    public IReadOnlyList<ICustomUiTab> CustomUiTabs => [];
    public IReadOnlyDictionary<string, SettingValue>? SettingsValues { get; set; }
    public int Calls { get; private set; }
    public ResolverResult Resolve(ICombatFrame frame, string resolverKey, long epoch) { Calls++; return resolve(resolverKey); }
    public void Dispose() { }
}
