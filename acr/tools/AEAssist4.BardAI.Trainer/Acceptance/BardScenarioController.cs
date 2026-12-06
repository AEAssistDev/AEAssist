using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using ActionTarget = AEAssist4.CombatRoutine.Contracts.ActionTarget;
// UseWindowsForms 会把 System.Windows.Forms.Binding 也拉进来，这里要的是 Contracts 的那个。
using Binding = AEAssist4.CombatRoutine.Contracts.Binding;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Simulator.DalamudMock;

namespace AEAssist4.BardAI.Trainer;

// 模拟器的 Bard 场景枚举（确定性场景，供 --bard-smoke 与窗口面板选择）。
public enum BardSimulatorScenario : byte
{
    Countdown,
    SingleTarget,
    // 开场爆发刚打完的跑道：与 SingleTarget 同一套实体布局，只是世界被铺成了战斗中途的状态
    //（四个爆发手段都在复唱里、歌已经唱起来了）。
    PostOpener,
    Area,
    PartyUtility,
    SourceLoss,
    PlanInterruption,
    SettingsHotkeyTimeline,
    CombatReload,
    FailedCandidateLeavesNoRotation
}

// Bard 场景控制器：选场景、给世界做一次 setup、注入一次交互。
//
// 它不实现任何 MemApi 接口。帧、动作机制与时间都在 `SimulatedCombatWorld` 里——那边才是"提交之后
// 帧里看到什么、IsReady 返回什么"的唯一真相来源，场景不各算一份。
//
// 场景在这里只做 setup：给世界铺初值（玩家/遭遇/实体/队伍/状态/量谱），并注入一次交互。
// 技能表不归它——那是职业包的世界数据面（`JobPackRegistry.For(JobId.Bard)!.World`），场景能改的只有状态。
// 它不引入另一份常量表，也不自己造帧数据或回答任何"能不能用"。
// 时间同理：这里没有第二个 `_nowMs`，`Advance` 只是转发给世界。
// 读侧也一样：提交计数与最近动作都从世界取，场景不另记一份。
public sealed class BardScenarioController
{
    // 一次推进的默认时长（切场景时也走这一格）。它不是"每帧涨一点"——推进是显式动作，
    // 渲染帧数与模拟时间无关。
    public const long DefaultAdvanceMs = 100;

    // `--combat-run` 跑道的回归等级。基线那组计数（GCD 48 / oGCD 28 / 动作 17 种 / 合计 76 发）
    // 按这一级定义：世界默认的 90 级会锁住 92 级的 heartbreak-shot，于是 oGCD 少 10 发、
    // 用过的动作少 2 种。
    // `--level=N` 仍然覆盖它：那是等级门的调试路径，数字会变，不是回归路径。
    public const byte CombatRunLevel = 100;

    // 模拟器没有"用户配置的爆发药"这回事，所以环境替它挑一瓶：诗人职业包声明的 `IJobWorld.Potion`
    // （4级巧力之宝药 49235，与 `MockMemApiData.DexterityPotionItemId` 同一瓶；1500ms 动画锁 +
    // 状态 49 的 ×1.10/30s 增伤 + 270 秒 HQ 复唱）。真机上这一步是宿主按玩家职业与用户设置解析，
    // 模拟环境里没有那份配置，于是由环境声明一次——这也让药水那条路径在模拟器里是活的，
    // 而不是永远"解析不出"。不许再自己拼一条：训练器 `TrainingWorld.Create` 引用的是同一份，
    // 两条跑道对不上就是"训练/验证两个世界"。
    private readonly SimulatedActionSpec PotionSpec;

    // 场景构造时就解析药水：缺诗人包要在这时候明确失败，而不是跑到某次声明时才暴露成空表。
    public BardScenarioController()
    {
        PotionSpec = BardWorld().Potion
            ?? throw new InvalidOperationException(
                "诗人职业包没有声明爆发药：模拟器场景必须使用完整的诗人包（Output/<配置>/ACR/BardAI/BardAI.jobpack.dll）。");
    }

    private readonly SimulatedCombatWorld _world = new();
    private RotationManager? _manager;
    private IRotationUiService? _ui;
    private IBindingDispatcher? _dispatcher;
    private bool _interactionPending;
    // `--level=N` 打进来的等级覆盖；null = 沿用世界默认的 90 级（`SimulatedPlayer.Default`）。
    private byte? _levelOverride;
    // `--skill-speed=N` 打进来的满级技能速度覆盖；null = 沿用 2500ms 基准。
    private uint? _skillSpeedOverride;
    // `--spell-speed=N` 打进来的满级咏唱速度覆盖；null = 不缩放读条。
    private uint? _spellSpeedOverride;
    // `--crit=N` / `--dh=N` / `--det=N` 打进来的满级面板副属性；null = 裸装基准（420/420/440）。
    // 真机读数从 `stats` RPC section 抄（`PlayerState.Attributes[27/22/44]`）。
    private uint? _criticalHitOverride;
    private uint? _directHitOverride;
    private uint? _determinationOverride;
    // 场景要切换的两个 rotation 的 key，Attach 时解析一次；缺包时为 null。
    private string? _bardKey;

    public BardSimulatorScenario Scenario { get; private set; } = BardSimulatorScenario.Countdown;
    public string LastOperation { get; private set; } = "Waiting for production Bard session";

    // 面板读数直接读世界：动作是世界的本事，计数也只在世界中产生（提交在 `TryUseAction` 里）。
    // 换场景时由世界的 `ClearSubmissionCounters` 归零，所以这里不是"另记一份"。
    public int ActionRequests => _world.ActionRequests;
    public uint LastActionId => _world.LastActionId;

    /// <summary>本场景驱动的模拟战斗世界。宿主与测试从它读帧、读帧外标量、读时间、读动作。</summary>
    public SimulatedCombatWorld World => _world;

    /// <summary>设置/清掉等级覆盖（`--level=N`）。null = 沿用世界默认的 90 级（只记下"没有覆盖"，
    /// 不动世界——下一次 `Reset()` 就会把玩家带回默认）。</summary>
    public void SetLevelOverride(byte? level)
    {
        _levelOverride = level;
        // 落值时就写一次世界，不等第一次 `Select`：起手（面板还没选场景）与从不 `Select` 的路径
        // （`--combat-smoke`）都靠这一下，否则 `--level=50` 起手显示的是 90 级。
        // `ApplyScenarioToWorld` 里 `Reset()` 之后那次才是权威路径（`Reset()` 会把玩家打回默认），
        // 这里只是把它提前一次。
        if (level is { } value) _world.SetPlayerLevel(value);
    }

    /// <summary>设置/清掉满级技能速度覆盖（`--skill-speed=N`）；null = 2500ms 基准。
    /// 与等级一样，在每次 `Reset()` 之后、`DeclareRange` 之前重新施加——速度只影响声明进表的 GCD 行。</summary>
    public void SetSkillSpeed(uint? skillSpeed)
    {
        _skillSpeedOverride = skillSpeed;
        _world.SetSkillSpeed(skillSpeed);
    }

    /// <summary>设置/清掉满级咏唱速度覆盖（`--spell-speed=N`）；null = 不缩放读条。</summary>
    public void SetSpellSpeed(uint? spellSpeed)
    {
        _spellSpeedOverride = spellSpeed;
        _world.SetSpellSpeed(spellSpeed);
    }

    /// <summary>设置/清掉面板副属性覆盖（`--crit` / `--dh` / `--det`）；null = 裸装基准。
    /// 与等级/速度一样，每次 `Reset()` 之后要重新施加（`Reset` 会打回裸装面板）。</summary>
    public void SetCombatStats(uint? criticalHit, uint? directHit, uint? determination)
    {
        _criticalHitOverride = criticalHit;
        _directHitOverride = directHit;
        _determinationOverride = determination;
        ApplyCombatStats();
    }

    private void ApplyCombatStats()
    {
        var baseStats = SimulatedCombatStats.Level100Base;
        _world.SetCombatStats(new SimulatedCombatStats(
            _criticalHitOverride ?? baseStats.CriticalHit,
            _directHitOverride ?? baseStats.DirectHit,
            _determinationOverride ?? baseStats.Determination));
    }

    public void Attach(RotationManager manager, IRotationUiService ui, IBindingDispatcher dispatcher, string? acrRootDirectory = null)
    {
        _manager = manager;
        _ui = ui;
        _dispatcher = dispatcher;
        if (!string.IsNullOrWhiteSpace(acrRootDirectory))
        {
            if (!Directory.Exists(acrRootDirectory))
                throw new DirectoryNotFoundException($"ACR root directory not found: {acrRootDirectory}");
            manager.SetAcrRootDirectory(acrRootDirectory);
        }

        manager.ReloadAll();
        _bardKey = FindRotationKey("AEAssist.ACR.BardAI", "ai.bard");
        ApplyRotationForScenario(Scenario);
        LastOperation = _bardKey is not null ? "Production Bard loaded" : "Build AEAssist.ACR.BardAI to enable Bard scenarios";
    }

    /// <summary>
    /// 无头跑道（<c>--ai-run</c> / <c>--combat-run</c> 与 xUnit 里的同装配）开局把 AI 面板钉回
    /// "爆发开 + DoT 开"。
    ///
    /// <para>
    /// 为什么需要它：面板是持久化的（`%TEMP%/AEAssist4Sim/.../rotation-control-panel.json`），
    /// 而 `SettingsHotkeyTimeline` 场景会真的把 `dots.off` 落盘。跑过那条场景之后，之后每一场
    /// 无头推演都带着"DoT 关"开局，表现在读数上就是"整场 DoT 威力 0、伶牙俐齿一次不用"——
    /// 看起来像策略退化，其实是被上一场的持久化设置关掉了。
    /// </para>
    ///
    /// <para>
    /// 只给无头入口调用：交互模式里这些开关是用户的，不该被程序重置。每次无头入口开局都调一次——
    /// 跑过一条命令落下的开关会带进下一条命令的读数。
    /// </para>
    /// </summary>
    public void PinHeadlessToggles()
    {
        _dispatcher?.Dispatch(new Binding(BindingKind.Mutation, FrameworkBurst.Enable));
        _ui?.Current?.ApplyMutation("dots.on");
    }

    public void Select(BardSimulatorScenario scenario)
    {
        Scenario = scenario;
        _world.Advance(DefaultAdvanceMs);
        _world.ClearSubmissionCounters();
        // 全仓只剩一个 ACR 包，所有场景都跑它。
        ApplyRotationForScenario(scenario);
        ApplyScenarioToWorld(scenario);
        LastOperation = scenario.ToString();

        _interactionPending = true;
    }

    /// <summary>把选中的场景铺到世界上。场景只做赋值与声明，不做战斗规则——规则是世界的本事。</summary>
    private void ApplyScenarioToWorld(BardSimulatorScenario scenario)
    {
        _world.Reset();
        // 等级覆盖每次都要在 `Reset()` 之后重新施加：`Reset()` 会把玩家打回 `SimulatedPlayer.Default`
        // 的 90 级。漏这一行不会报错，只是切场景之后静默走另一条分支（`--level=50` 悄悄变回 90），
        // 所以 `LevelOverrideSurvivesScenarioSelection` 钉着这条。
        if (_levelOverride is { } level) _world.SetPlayerLevel(level);
        _world.SetSkillSpeed(_skillSpeedOverride);
        _world.SetSpellSpeed(_spellSpeedOverride);
        ApplyCombatStats();
        // 技能表是职业包那一份（`IJobWorld.Actions`），场景不各声明一份：它就是模拟环境
        // 版的 Lumina `Action` 表，表里的行不随战斗变，环境按 id 查行——场景能改的始终只有状态。
        // 药水也在这一份里：模拟器替用户挑的那瓶（`PotionSpec`）同样属于环境，不属于某个场景。
        // 不在表里的动作仍然打不出去，漏了照样当场可见（面板会报出动作 id 与原因）。
        // 每个场景按构造声明的都是同一张表，所以"漏"已经产生不了；这条路径今天只在 rotation
        // 提交了一个表外 id 时才走得到。
        _world.DeclareRange([.. BardWorld().Actions, PotionSpec]);
        // 量谱规则/增伤/分段威力/段数/暴击直击节拍：每个场景都要铺。漏铺不会报错，只会让交互模式下
        // 的读数变成另一回事（灵魂之声攒不起来、Apex 固定按 140 打），循环在真机上成立、在模拟器里不成立。
        // 铺的是环境数据，不是场景状态——所以它与 `--combat-run` 走的是同一个方法。
        DeclareBardEnvironment();
        _world.SetPotionItemId(BardWorld().Potion?.ActionId ?? 0u);
        _world.SetEncounter(scenario == BardSimulatorScenario.Countdown
            ? SimulatedCombatWorld.DefaultEncounter with { CountdownRemainingMs = 15_000 }
            : SimulatedCombatWorld.DefaultEncounter);
        _world.SetUserTargetObservation(TargetObservationOrigin.User, MainTargetObjectId, CombatEntityCategory.Hostile);

        // SourceLoss 场景：来源整体不可用 → 发布器整帧跳过（回调不执行）。此时实体/队伍/状态
        // 都不必铺——读它们的分区一律报失败，不会填乐观默认值。
        if (scenario == BardSimulatorScenario.SourceLoss)
        {
            _world.SetSourceLoss(true);
            return;
        }

        // 只有这两个场景多两个可打的目标，其余只有一个主目标——保持与既有断言一致。
        SimEntity[] entities = scenario is BardSimulatorScenario.Area or BardSimulatorScenario.SettingsHotkeyTimeline
            ?
            [
                Friendly(PartyMemberObjectId),
                Hostile(MainTargetObjectId, Vector3.Zero, "Training Dummy"),
                Hostile(8, new(2, 0, 0), "Second Dummy"),
                Hostile(9, new(4, 0, 0), "Third Dummy")
            ]
            : [Friendly(PartyMemberObjectId), Hostile(MainTargetObjectId, Vector3.Zero, "Training Dummy")];
        _world.SetEntities(entities);
        // 角色/位置/hitbox/读条都填上：真实来源会给这些，模拟器不给的话作者的规则在模拟器里会走另一条分支。
        _world.SetParty([
            new PartyMemberSnapshot(1, PartyMemberObjectId, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)
            {
                Role = JobRole.RangedDps, PositionYalms = Vector3.Zero, FacingRadians = 0f, HitboxRadiusYalms = 0.5f,
                IsCasting = false, CastActionId = null, CastRemainingMs = null, IsTargetable = true
            },
            new PartyMemberSnapshot(2, 2, JobId.WhiteMage, 100, 35, 100, 10_000, 10_000, false)
            {
                Role = JobRole.Healer, PositionYalms = new(0f, 0f, 5f), FacingRadians = 0f, HitboxRadiusYalms = 0.5f,
                IsCasting = false, CastActionId = null, CastRemainingMs = null, IsTargetable = true
            }
        ]);
        // 自己身上的 DoT：不可驱散；队友身上那条同理。CanDispel 报 false 是"查到表了，表说不可以"。
        _world.SetStatuses([
            new StatusSnapshot(MainTargetObjectId, 1200, 1, 20_000, 0) { CanDispel = false },
            new StatusSnapshot(MainTargetObjectId, 1201, 1, 20_000, 0) { CanDispel = false }
        ]);

        // PostOpener 场景再往前铺一步：开场爆发刚打完 20 秒。上面公共那一份已经把单目标布局与目标身上
        // 那两条 DoT 铺好了（"打到一半"本来就有 DoT 在跳），这里只补这个时点特有的那几项。
        //
        // 铺的是起手那几发——`src/AEAssist.ACR.BardAI/Runtime/BardAiPlans.cs` 的开场序列里一起交出去的
        // Battle Voice / Wanderer's Minuet / Radiant Finale / 药水 / Raging Strikes，加上爆发窗口里那一发
        // Barrage。差任何一个，这个场景就不诚实：拿它调循环会看到某个本该在复唱里的技能脱节地开出去。
        // Wanderer's Minuet 不铺复唱，而是铺成"正在唱"——它在那一刻交出去，此刻的后果就是歌在生效。
        //
        // 铺的是状态不是历史：`ActionRequests`、动作序号与 `LastActionId` 都不动，所以 ACR 侧基于历史
        // 的读数（`RecentlyUsedAction`）在这个场景里读不到那段爆发——这是 `PutOnRecast` 注释里记下的
        // 那处可预期差异。
        //
        // 只铺技能表里真能出手的那几个：refulgent-arrow / shadowbite / blast-arrow / resonant-arrow /
        // radiant-encore 这五个的 proc 供给（HawksEye 3861 / Blast Arrow Ready 2692 / Resonant Arrow Ready 3862 /
        // Radiant Encore Ready 3863 / 纷乱箭 128）现在由 burst-shot、barrage、apex-arrow、radiant-finale 施加
        // （见 `BardDefaults`），但本场景没有提交过那几发——所以它们的门此刻仍是关的，围着它们写断言
        // 等于静默地什么都不验。灵魂之声给 60 只是让量谱有个像样的读数（apex-arrow 的门是量谱不是状态，
        // 它因此变得可用——那是量谱读数的自然结果，不是这里特意为它铺的）。
        if (scenario == BardSimulatorScenario.PostOpener)
        {
            _world.PutOnRecast(RagingStrikesId, ParkedBurstElapsedMs);
            _world.PutOnRecast(BattleVoiceId, ParkedBurstElapsedMs);
            _world.PutOnRecast(RadiantFinaleId, ParkedBurstElapsedMs);
            _world.PutOnRecast(BarrageId, ParkedBurstElapsedMs);
            // 药水的复唱走另一张表（道具的复唱是普通倒计时，不留充能记录），所以要单独铺。
            _world.PutItemOnRecast(MockMemApiData.DexterityPotionItemId, ParkedBurstElapsedMs);
            // 歌已经唱起来：Wanderer's Minuet 剩 20 秒、诗心 1 层、灵魂之声 60。
            // 剩余时间故意取一个与世界默认量谱不同的值（默认是 30 秒、诗心 2、灵魂之声 80），测试才分得出
            // "这里铺过"与"这里没铺、读到的是默认那份"。
            _world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1,
                new BardGauge(BardSong.WanderersMinuet, 20_000, 1, 60, BardCoda.None, BardCoda.None, BardCoda.None)));
        }
    }

    // 诗人环境的那一半声明：量谱累积规则 + 增伤 + 分段威力/段数 + 暴击直击节拍。
    // 它与技能表是同一份地位（环境数据，不是场景状态），所以场景与 `--combat-run` 铺的是同一份。
    // 少任何一条都不会抛：循环只是悄悄按另一个世界跑（灵魂之声不涨、Apex 固定 140、纷乱箭不 3 段）。
    private void DeclareBardEnvironment()
    {
        var world = BardWorld();
        _world.DeclareGaugeRules([.. world.GaugeRules]);
        _world.DeclareDamageModifiers([.. world.DamageModifiers]);
        _world.DeclareRateModifiers([.. world.RateModifiers]);
        _world.DeclarePotencyScalings([.. world.PotencyScalings]);
        _world.DeclareLinearPotencyScalings([.. world.LinearPotencyScalings]);
        _world.DeclareHitScalings([.. world.HitScalings]);
        // 队伍抽象与训练器同一份（`TrainingWorld.Create`）：模拟器/训练器是两条验证跑道，
        // 铺的值不一样就会变成"训练/验证两个世界"，而这种事不会抛异常，只会让读数对不上。
        _world.DeclareParty(SimulatedPartySpec.Default);
    }

    // 诗人职业包的世界数据面。模拟器场景必须有诗人包：缺包时明确报出"该构建哪一半"，
    // 而不是静默跑一套空表（那会变成"循环什么都不打、但没人知道为什么"）。
    private static IJobWorld BardWorld() => JobPackRegistry.For(JobId.Bard)?.World
        ?? throw new InvalidOperationException(
            "模拟器场景必须装有诗人职业包：Output/<配置>/ACR/BardAI/BardAI.jobpack.dll 没有注册成功（先构建 ACR 半边，再跑模拟器）。");

    // rotation 缺席时保持当前选择不动——某个包没构建不该把别的场景一起搞坏。
    private void ApplyRotationForScenario(BardSimulatorScenario scenario)
    {
        _ = scenario;
        if (_bardKey is not null) _manager?.SelectRotationByKey(_bardKey);
    }

    private string? FindRotationKey(string packageId, string rotationId)
        => _manager?.Snapshot.LoadedRotations
            .FirstOrDefault(x => x.Identity.PackageId.Value == packageId && x.Identity.RotationId.Value == rotationId)?.Key;

    public void ProcessInteraction()
    {
        if (!_interactionPending) return;
        _interactionPending = false;

        var current = _manager?.Snapshot.CurrentRotation;
        if (current is null) return;
        switch (Scenario)
        {
            case BardSimulatorScenario.PlanInterruption:
                // AI 包没有"起手热键"：起手由开怪自动激活，所以这里改派它的手动控制命令
                // （命名命令的派发路径与热键完全相同），制造一次玩家干预。
                _dispatcher?.Dispatch(new Binding(BindingKind.Command, "SuppressBurst"), current.SessionKey);
                _dispatcher?.Dispatch(Priority("request.troubadour", "troubadour", ActionTarget.Self), InvocationKind.NamedCommand, "simulator.interrupt", current.SessionKey);
                break;
            case BardSimulatorScenario.SettingsHotkeyTimeline:
                _dispatcher?.Dispatch(new Binding(BindingKind.Mutation, FrameworkBurst.Enable), current.SessionKey);
                _ui?.Current?.ApplyMutation("dots.off");
                _dispatcher?.Dispatch(Priority("request.iron-jaws", "iron-jaws", ActionTarget.CurrentTarget), InvocationKind.Hotkey, "hotkey.iron-jaws", current.SessionKey);
                break;
            case BardSimulatorScenario.CombatReload:
                var oldKey = current.SessionKey;
                _manager!.Reload(current.FolderName);
                var replacement = _manager.Snapshot.CurrentRotation;
                LastOperation = replacement is null ? "Combat reload left no rotation"
                    : replacement.SessionKey != oldKey ? "Combat reload replaced session"
                    : "Combat reload did not replace the session";
                break;
            case BardSimulatorScenario.FailedCandidateLeavesNoRotation:
                RunFailedCandidate(current.FolderName);
                break;
        }
    }

    /// <summary>把模拟时间往前推。推进是显式动作：渲染多少帧都不会让时间自己走。</summary>
    public void Advance(long deltaMs = DefaultAdvanceMs) => _world.Advance(deltaMs);

    // ── `--combat-run` 的跑道 ────────────────────────────────────────
    //
    // 120 秒连续推演要的是一份从零开始的战斗：量谱无歌、没有动作在复唱、没有待投递的历史。
    // 因此它不能复用某个场景的 setup（那些铺的是"打到一半"），得自己铺一遍。
    // 铺的都是世界里既有的事实，没有新增口子。

    /// <summary>
    /// 给 `--combat-run` 铺跑道：清空世界 → 铺单目标战斗的实体/队伍/遭遇 → 声明整张技能表
    /// （环境那一份 + 模拟器替用户挑的那瓶药）与两条量谱累积规则 → 量谱清零。
    ///
    /// 量谱刻意取"无歌、灵魂之声 0、诗心 0"，不是世界的 `DefaultGauge`（那一份是
    /// "Wanderer's Minuet 已生效、剩余 30 秒、诗心 2、灵魂之声 80"）：从有歌起手就跳过了
    /// "无歌恢复"这条规则（`BardTriggerTable` 判 `ActiveSong == BardSong.None` 的那个分支），
    /// 而那条分支正是本推演要覆盖的起手路径。
    /// </summary>
    public void SetupCombatRun()
    {
        _world.Reset();
        // 回归基线是在满级测的（见 `CombatRunLevel`）；`Reset()` 会把玩家打回世界的 90 级，所以这一步
        // 必须无条件落值，不能只在 `--level=N` 给了覆盖时才写。漏掉它不会报错，只会让 oGCD 基线
        // 从 28 变成 18，而失败消息里看不出"少的是一个 92 级的技能"。
        _world.SetPlayerLevel(_levelOverride ?? CombatRunLevel);
        _world.SetSkillSpeed(_skillSpeedOverride);
        _world.SetSpellSpeed(_spellSpeedOverride);
        ApplyCombatStats();

        _world.DeclareRange([.. BardWorld().Actions, PotionSpec]);
        DeclareBardEnvironment();
        _world.SetPotionItemId(BardWorld().Potion?.ActionId ?? 0u);
        _world.SetEncounter(SimulatedCombatWorld.DefaultEncounter);
        _world.SetUserTargetObservation(TargetObservationOrigin.User, MainTargetObjectId, CombatEntityCategory.Hostile);
        _world.SetEntities([Friendly(PartyMemberObjectId), Hostile(MainTargetObjectId, Vector3.Zero, "Training Dummy")]);
        _world.SetParty([
            new PartyMemberSnapshot(1, PartyMemberObjectId, JobId.Bard, 100, 100, 100, 10_000, 10_000, false)
            {
                Role = JobRole.RangedDps, PositionYalms = Vector3.Zero, FacingRadians = 0f, HitboxRadiusYalms = 0.5f,
                IsCasting = false, CastActionId = null, CastRemainingMs = null, IsTargetable = true
            }
        ]);
        // 玩家目标锁定在主目标上：生产循环的 DoT / 打击规则都要读当前目标。
        _world.SetCurrentTarget(MainTargetObjectId);
        _world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        // 铺一个"GCD 刚打出去"的起点：把 GCD 复唱组铺成已过去 0 毫秒（= 剩余满格的 2500ms）。
        //
        // 这一格不是装饰。生产循环的插槽窗口（`ExecutionWindow.WeavesThatFit`）算的是
        // `(GCD剩余 − 动画锁 − 延迟 − 余量) / 每插预算` 的整数截断：GCD 2500ms、预算 600ms、
        // 延迟 80 + 余量 100 之下，只有 GCD 剩余 > 780ms 时它才非零。而从"复唱组的空条目"起手时
        // `GetRemainingGCDMs()` 报 0（`RecastState.Full` 的 Elapsed = Total），窗口恒为 0——
        // 于是"无歌恢复"触发规则请求的 `recovery.burst` 序列（`BardPlans.cs:104` 起，第一步就是 oGCD
        // Wanderers Minuet）永远插不进去、plan 卡在第一步、一个 GCD 都不出手，整场推演 0 提交。
        // 所以这一格是整条推演的起跑条件，不是可选的初始化。
        //
        // 铺成"刚打出去"之后，第一帧的 GCD 剩余就是满格 2500ms → 窗口开 → plan 的第一步当帧就能插。
        // 铺的是状态不是历史：`ActionRequests`、动作序号与 `RecentlyUsedAction` 都不动
        //（`PutOnRecast` 的既定语义），所以循环看到的只是"这一发正在转"。
        _world.PutOnRecast(BardWorld().Actions[0].ActionId, GcdSeedElapsedMs);
        _world.ClearSubmissionCounters();
        LastOperation = "Combat run seeded (songless, zero gauge, GCD just used)";
    }

    /// <summary>
    /// 当前 rotation 的 catalog 里声明的动作 key（`CombatRoutineService` 据此配置采样面，
    /// `Scheduling/CombatRoutineService.cs:636`）。没有任何 rotation 时返回 null。
    ///
    /// `--combat-run` 的"被拒的提交里没有『未声明』那一类"最后一道账要读它：世界按技能表判
    /// "在不在表里"，而真实提交路径上还有一层"rotation 声明了这个动作"——两层都齐了，那一类失败才真的为零。
    /// </summary>
    public IReadOnlyList<string>? DeclaredActionKeys()
    {
        var rotation = _manager?.Snapshot.CurrentRotation?.Rotation;
        if (rotation is null)
            return null;

        var keys = new List<string>(rotation.ActionCatalog.Entries.Count);
        foreach (var entry in rotation.ActionCatalog.Entries)
            keys.Add(entry.Key.Value);
        return keys;
    }

    private void RunFailedCandidate(string folderName)
    {
        var badRoot = Path.Combine(Path.GetTempPath(), "AEAssist4.Simulator.Bard", Guid.NewGuid().ToString("N"), folderName);
        Directory.CreateDirectory(badRoot);
        try
        {
            _manager!.ReloadAll([badRoot]);
            // 严格 break-before-make：全部旧会话先关掉，再读磁盘。badRoot 里没有 DLL，加载失败就缺席——
            // 所以这里必然是"没有当前 rotation"，没有会话兜底。
            LastOperation = _manager.Snapshot.CurrentRotation is null
                ? "Failed candidate left no rotation (break-before-make)"
                : "Failed candidate unexpectedly left a rotation loaded";
        }
        finally
        {
            try { Directory.Delete(Directory.GetParent(badRoot)!.FullName, true); } catch (IOException) { }
        }
    }

    private static PriorityRequestTemplate Priority(string source, string action, ActionTarget target) =>
        new(source, new(action), ActionLane.Utility, PriorityClass.Forced, 100, target, WeaveTiming.Asap, 3_000, null, source, PriorityInterruptionPolicy.InterruptPlan);

    private const ulong PartyMemberObjectId = 1;
    private const ulong MainTargetObjectId = 7;

    // `--combat-run` 起手把 GCD 复唱组铺成"已经过去这么多毫秒"= 刚打出去（剩余满格）。
    // 为什么必须是这个值而不是"打到一半"，见 `SetupCombatRun` 的注释。
    private const long GcdSeedElapsedMs = 0;

    // PostOpener 场景要铺进复唱里的那四个爆发手段。id 与诗人包的动作目录（`Valuation/` 下的 catalog）同一批——
    // 模拟器项目不依赖任何 ACR 包，所以这里只能写字面量，靠注释点名（表里那几条同 id 的复唱时长由
    // 诗人职业包的动作表给出真机值）。
    private const uint RagingStrikesId = 101, BattleVoiceId = 118, RadiantFinaleId = 25785, BarrageId = 107;

    // 铺进去的"已过去量"：前三条各 120 秒复唱、Radiant Finale 110 秒、药水 30 秒，20 秒都还远没转好——
    // 正是"爆发刚过去一会儿"。
    private const long ParkedBurstElapsedMs = 20_000;

    // 模拟器只把主目标（id 7）当 Boss：够覆盖"这个事实能读到"这条路径，不假装把宿主的 boss 判定整个搬了进来。
    // 血量要给出来：`ApplyDamage`/`ApplyHeal` 只动声明了血量的实体，没声明的就当它不吃伤害——
    // 而"血量归零 → 已死亡 + 不可选中"这条路只有先有血量才走得通。
    private static SimEntity Friendly(ulong id) => new(new EntitySnapshot(id, 1, CombatEntityCategory.Friendly, Vector3.Zero, 0, 0, null, null, null, null, true, false, false, null, DummyHp, DummyHp, null, null, null)
    {
        IsBoss = false,
        ShieldPercent = 0
    }, "SimPlayer");

    // 目标自身是否进战由场景单独声明；默认未知，不能在尚未开怪的倒计时里写成 true。
    private static SimEntity Hostile(ulong id, Vector3 position, string name) => new(new EntitySnapshot(id, 1, CombatEntityCategory.Hostile, position, 1, 0, null, null, null, null, true, true, false, null, DummyHp, DummyHp, null, null, null)
    {
        IsBoss = id == MainTargetObjectId,
        ShieldPercent = 0
    }, name);

    private const uint DummyHp = 10_000;
}
