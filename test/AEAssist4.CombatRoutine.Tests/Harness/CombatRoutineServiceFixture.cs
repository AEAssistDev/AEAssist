using System.Reflection;
using System.Runtime.InteropServices;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using Xunit;
// 逐类型别名：不引入整个 MemApi 命名空间，否则其 ActionKind 会与契约侧同名枚举打架。
using ContractActionKind = AEAssist4.CombatRoutine.Contracts.ActionKind;
using ContractErrorCode = AEAssist4.CombatRoutine.Contracts.ErrorCode;
using ResolvedActionTarget = AEAssist4.Framework.MemApi.ResolvedActionTarget;

namespace AEAssist4.CombatRoutine.Tests;

// 真 `CombatRoutineService` 的无头夹具：一个来源同时扮演"帧发布器的来源"与"实时读取的来源"，
// 正是生产里的形状（`CombatFramePublisher` 与 `CombatRoutineService` 拿的是同一个 `ICombatFrameSnapshotSource`）。
//
// 用它的两族测试都在钉同一个缝合面——服务自己那三个 `IActionExecutionHost` 成员：
//   `Freeze`（锁定目标）/ `ValidateLive`（提交前复核）/ `Request`（真正下发）。
// 它们跑的是真实现，只有 `IMemApiAction` 等外部适配器换成可编程替身，因为
// `ActionManager.Instance()` 在无头进程里直接抛（见 `Framework/MemApi/AGENTS.md` 的甲族说明）。
//
// 两条装配约束不是啰嗦，都有实测代价：
//   1. 发帧必须走服务自己那台发布器（构造函数里反射取 `_frames`）。另建一台的话，
//      `SetCurrentRotation` → `ConfigureActions` 落在另一边，测试发出的帧里动作表是空的，
//      `Freeze` 会先报 `ActionUnavailable`，目标那一段根本走不到。
//   2. rotation 必须是真 `PackageRotationProxy`：它只从 `Metadata` 里取动作 catalog 去
//      `ConfigureActions`（`CombatRoutineService.SetCurrentRotation`），自己写的 rotation 替身接不上动作表。
internal sealed class CombatRoutineServiceFixture : ICombatFrameSnapshotSource
{
    // 帧里与对象表里那个敌人的 ObjectId。
    public const ulong Slot = 9;
    // 玩家/执行者 ObjectId。
    public const ulong ActorId = 1;
    // 冻结那一刻实体的 DataId。
    public const uint DataIdOfA = 100;
    // 槽位回收之后顶替上来的那个实体的 DataId。
    public const uint DataIdOfB = 200;
    // catalog 里那条动作的实际 id。
    public const uint ActualActionId = 1;
    // 第二条动作：目录声明 Friendly，用来证明"非敌对意图不过目标准入闸门"。
    public const uint FriendlyActionId = 2;

    private readonly CombatFramePublisher _publisher;
    private readonly PackageRotationProxy _rotation;

    public CombatRoutineServiceFixture(uint dataId, ActionCatalog? catalog = null, IMemApiAction? action = null)
    {
        ObjectTable.Add(Enemy(Slot, dataId));
        var configuration = new Configuration
        {
            // 夹具不测探针：关掉它，避免每条用例都往进程级日志 sink 里写 WORLD 行。
            Probe = new ProbeSettings { Enabled = false }
        };
        Service = new CombatRoutineService(
            action ?? CombatRoutineServiceStubs.Action(() => RangeCheck),
            CombatRoutineServiceStubs.Aura(),
            CombatRoutineServiceStubs.Client(),
            this,
            configuration,
            CombatRoutineServiceStubs.PluginInterface(),
            new EncounterTimelineLoader(),
            new CombatTimelineService(),
            new WorldProbe(configuration, CombatRoutineServiceStubs.Action(), CombatRoutineServiceStubs.Aura()));
        _publisher = (CombatFramePublisher)typeof(CombatRoutineService).GetField("_frames", BindingFlags.Instance | BindingFlags.NonPublic)!.GetValue(Service)!;
        _rotation = InstallRotation(catalog);
        Host = new ReportingExecutionHost(Service);
        Scheduler = new CombatScheduler();
        Scheduler.InstallPublication(_rotation);
    }

    public List<EntitySnapshot> ObjectTable { get; } = [];

    public CombatRoutineService Service { get; }

    public ReportingExecutionHost Host { get; }

    public CombatScheduler Scheduler { get; }

    public PackageRotationProxy Rotation => _rotation;

    // 采样那一刻的钩子：实体分区刚拷进缓冲时调用。回收落在这个点上，快照里就还是旧的那个单位。
    public Action? AfterSampled { get; set; }

    // `CheckActionRange` 的回答。默认 Ok；测试视线阻挡时切成 LineOfSightBlocked。
    public ActionRangeCheck RangeCheck = ActionRangeCheck.Ok;

    // 把槽位换成另一个实体（模拟 actor 槽位回收）。
    public void Recycle(uint dataId)
    {
        ObjectTable.Clear();
        ObjectTable.Add(Enemy(Slot, dataId));
    }

    public ExecutionHostState OpenState() => new(1_000, ActorId, 1_000, 2_500, 0, false);

    // 发一帧并交给调度器。读数取自回调返回之后：`CombatScheduler.ExecuteFrame` 的返回值在
    // 提交路径上会被 attempt 的终态覆写（FireAndForget 当帧就确认），帧内读到的 `LastResult`
    // 不一定是"这一帧最后的结果"。
    public (bool Published, ContractErrorCode ErrorCode, AttemptId? AttemptId) Execute(Action<CombatFrame> body)
    {
        var published = _publisher.TryPublish(body);
        return (published, Scheduler.LastResult.ErrorCode, Scheduler.LastResult.AttemptId);
    }

    public static EntitySnapshot Enemy(ulong objectId, uint dataId) => new(objectId, dataId, CombatEntityCategory.Hostile, default, 1, 0, null, null, null, null, true, true, false, null, null, null, null, null, null);

    // 非敌对但可选中的单位：训练假人 / 友好 NPC 的形状。
    public static EntitySnapshot Friendly(ulong objectId, uint dataId) => new(objectId, dataId, CombatEntityCategory.Friendly, default, 1, 0, null, null, null, null, true, false, false, null, null, null, null, null, null);

    // 队友：分类与敌对事实都不是敌对，但玩家可以指着他。
    public static EntitySnapshot Member(ulong objectId, uint dataId) => new(objectId, dataId, CombatEntityCategory.PartyMember, default, 1, 0, null, null, null, null, true, false, false, null, null, null, null, null, null);

    public static ActionIntent OgcdAt(ulong objectId) => new(new("recycled"), ContractActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.ForObjectId(objectId), Source: "test");

    public static ActionIntent FriendlyOgcdAt(ulong objectId) => new(new("friendly"), ContractActionKind.Ogcd, ActionLane.Ogcd, ActionTarget.ForObjectId(objectId), Source: "test");


    private PackageRotationProxy InstallRotation(ActionCatalog? catalog = null)
    {
        var sessionKey = PackageSessionKey.Create("recycled");
        var registry = new PackageInvocationRegistry();
        registry.RegisterSession(sessionKey, () => { });
        catalog ??= new ActionCatalog([
            new(new("recycled"), ContractActionKind.Ogcd, ActualActionId, ActionTargetCompatibility.Hostile, false),
            new(new("friendly"), ContractActionKind.Ogcd, FriendlyActionId, ActionTargetCompatibility.Friendly, false)
        ]);
        ResolverCallback resolve = (_, _) => ResolverResult.Execute(OgcdAt(Slot));
        // 全限定：`AEAssist4.CombatRoutine` 命名空间（Core）里也有个 `Rotation` 类型，
        // 简名会被解析到它身上（`Create` 的签名不同，报的是 CS1501）。
        var frozen = AEAssist4.CombatRoutine.Contracts.Rotation.Create()
            .ActionCatalog(catalog)
            .Resolver(ResolverLane.Ogcd, "rule", resolve)
            .Freeze();
        var metadata = new RotationMetadata(
            new RotationIdentity(new PackageId("recycled.package"), new RotationId("recycled.rotation")),
            "recycled",
            "test",
            [JobId.Bard],
            1,
            100,
            "Combat",
            // resolver 声明必须从冻结里抄出来：`ResolverDirectory.Ensure` 读的是这份列表，
            // 漏了它连 lane 都不会被扫到（`PackageRotationProxy.cs:39`）。
            ResolverRegistrations: frozen.Resolvers,
            ActionCatalog: catalog);
        var callbacks = new PackageCallbackMap
        {
            // resolver 的 cell key 是 `"{lane}:{name}"`（`Rotation.cs:51`），不是光秃秃的名字：
            // `PackageRotationProxy.Resolve` 拿 `ResolverRegistration.Key` 直接查这张表（`:64`），
            // 键对不上就静默退化成 `NoDecision`——没有异常、没有日志。
            Resolvers = new Dictionary<string, CallbackId>(StringComparer.Ordinal) { ["Ogcd:rule"] = registry.Register(sessionKey, PackageCallbackKind.Resolve, resolve) },
            Commands = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
            Plans = new Dictionary<string, CallbackId>(StringComparer.Ordinal),
        };
        var proxy = new PackageRotationProxy(registry, sessionKey, metadata, callbacks, new RotationFactStore([], new TimelineInterpreter()));
        // 装了 rotation 的服务才能过 `ValidateLive` 的第一道闸（`_rotation is null` → `StaleSession`）。
        ((ICombatRoutineHost)Service).SetCurrentRotation(new LoadedRotation("recycled", "recycled.dll", proxy, null!, metadata.Identity, sessionKey));
        return proxy;
    }

    public CombatFrameHeader ReadHeader(long sampledAtMs) => new(sampledAtMs, 1, 1);
    // 帧时钟。默认 1000；测 TTL 的用例把它拨到过期前后。
    public long NowMs = 1_000;
    public long MonotonicTimeMs => NowMs;
    // 帧上的当前目标。默认就是夹具那个敌人，与 `ReadPlayer` 的 `CurrentTargetObjectId` 同一口径。
    public ulong? CurrentTargetObjectId = Slot;
    // 倒计时剩余毫秒；null = 不在倒计时。
    public long? CountdownMs;
    // 敌对列表是否报"支持"。false 时帧上是 Unavailable（列表规则不生效）。
    public bool EnemyListSupported;
    public List<EnemyListEntry> EnemyList { get; } = [];
    public bool TryReadCurrentTarget(out CurrentTargetSnapshot target) { target = new(CurrentTargetObjectId); return true; }
    public bool TryReadEncounter(out EncounterSnapshot encounter)
    {
        // 在战斗中、没有战斗时长/副本信息：这一层只关心倒计时与 InCombat，其余事实给默认值。
        encounter = new EncounterSnapshot(true, 0, CountdownMs, 1, null, DutyState.InProgress, 0, false, false, false, null);
        return true;
    }
    public bool SupportsEnemyList => EnemyListSupported;
    public bool TryCopyEnemyList(Span<EnemyListEntry> destination, out int count)
    {
        count = EnemyList.Count;
        for (var index = 0; index < Math.Min(count, destination.Length); index++)
            destination[index] = EnemyList[index];
        return true;
    }
    // 把实体表换成给定内容（测试非敌对当前目标、队友等形状）。
    public void SetEntities(params EntitySnapshot[] entities) { ObjectTable.Clear(); ObjectTable.AddRange(entities); }
    public PlayerSnapshot? ReadPlayer() => new(ActorId, JobId.Bard, 100, default, 0, 100, 100, 10_000, 10_000, IsMoving: false, IsCasting: false, CastActionId: null, CastRemainingMs: null, IsDead: false, InCombat: true, CurrentTargetObjectId: Slot);
    public bool TryCopyEntities(Span<EntitySnapshot> destination, out int count)
    {
        count = ObjectTable.Count;
        CollectionsMarshal.AsSpan(ObjectTable).Slice(0, Math.Min(ObjectTable.Count, destination.Length)).CopyTo(destination);
        AfterSampled?.Invoke();
        return true;
    }
    public bool TryCopyParty(Span<PartyMemberSnapshot> destination, out int count) { count = 0; return true; }
    public bool TryCopyStatuses(Span<StatusSnapshot> destination, out int count) { count = 0; return true; }
    // 声明的动作必须一条不多一条不少地回填（数量对不上发布器就整帧跳过），
    // 所以这里照声明逐条填，并把 `ResolvedId` 给成 `CanonicalId`——与
    // `MemApiCombatFrameSnapshotSource` 对"不求动作变形"的条目的做法一致。
    public bool TryCopyActionStates(ReadOnlySpan<ActionSamplerEntry> entries, Span<ActionStateSnapshot> destination, out int count)
    {
        count = entries.Length;
        for (var index = 0; index < entries.Length; index++)
        {
            var entry = entries[index];
            destination[index] = new(entry.Key, Availability.Available, entry.CanonicalId, entry.CanonicalId, true, true, 0, 0, 1, 1, 0, 0, 0, 0, 25, (ActionTargetCompatibility)entry.TargetCompatibility);
        }
        return true;
    }
    public int CopyEvents(long startExclusiveMs, long endInclusiveMs, Span<CombatEvent> destination, out EventLoss loss) { loss = new(EventLossKind.Complete, null); return 0; }
}

// 动作/光环/客户端/职责面：只接住用例真的会读到的成员，其余走值类型默认值——
// 不列出就是"这条用例不需要它"，不是"它等于默认值"。
internal static class CombatRoutineServiceStubs
{
    public static IMemApiAction Action(Func<ActionRangeCheck>? rangeCheck = null) => Proxy<IMemApiAction>((method, _) => method.Name switch
    {
        "IsUnlocked" or "IsLevelEnough" or "IsReady" => true,
        "CheckActionRange" => rangeCheck?.Invoke() ?? ActionRangeCheck.Ok,
        _ => DispatchProxyStub.Default(method.ReturnType)
    });

    // A range-0 self skill is only in range when the frozen target is the player itself.
    // This proxy reads the real CheckActionRange args so a test can model the game's 566
    // answer without calling ActionManager (which throws outside the game process).
    public static IMemApiAction ActionByTarget(Func<uint, ResolvedActionTarget, ActionRangeCheck> check) => Proxy<IMemApiAction>((method, args) => method.Name switch
    {
        "IsUnlocked" or "IsLevelEnough" or "IsReady" => true,
        "CheckActionRange" => check((uint)args![0]!, (ResolvedActionTarget)args[1]!),
        _ => DispatchProxyStub.Default(method.ReturnType)
    });

    public static IMemApiAura Aura() => Proxy<IMemApiAura>((method, _) => method.Name == "IsInCombat" ? true : DispatchProxyStub.Default(method.ReturnType));

    public static IMemApiClient Client() => Proxy<IMemApiClient>((method, _) => method.Name == "get_LocalPlayer" ? new PlayerInfo("test", 100, JobId.Bard, (uint)CombatRoutineServiceFixture.ActorId) : DispatchProxyStub.Default(method.ReturnType));

    public static Dalamud.Plugin.IDalamudPluginInterface PluginInterface() => Proxy<Dalamud.Plugin.IDalamudPluginInterface>((method, _) => method.Name == "GetPluginConfigDirectory" ? Path.GetTempPath() : DispatchProxyStub.Default(method.ReturnType));

    private static T Proxy<T>(Func<MethodInfo, object?[]?, object?> handler) where T : class =>
        DispatchProxyStub.Create<T>(handler);
}

// 报告型执行宿主：冻结与 live 校验仍由真服务回答（那才是被测的缝），
// 只把"游戏动作请求"换成一个计数——`Request` 被调到就等于动作发出去了。
internal sealed class ReportingExecutionHost(CombatRoutineService service) : IActionExecutionHost
{
    private readonly IActionExecutionHost _service = service;

    public int Requests { get; private set; }

    public ResolvedActionTarget? LastTarget { get; private set; }

    public FrozenSubmission Freeze(ActionIntent intent, CombatFrame frame) => _service.Freeze(intent, frame);

    public ContractErrorCode ValidateLive(ActionIntent intent, uint actualId, ResolvedActionTarget target) => _service.ValidateLive(intent, actualId, target);

    public bool Request(ActionIntent intent, uint actualId, ResolvedActionTarget target)
    {
        Requests++;
        LastTarget = target;
        return true;
    }
}
