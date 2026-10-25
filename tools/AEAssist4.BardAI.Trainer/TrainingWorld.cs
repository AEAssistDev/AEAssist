using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练用的战斗跑道。**与 `BardScenarioController.SetupCombatRun` 同一份铺法**（单目标、满级、无歌、
/// 量谱清零、GCD 铺成刚打出去）——差异只有"不经过 Simulator 项目"：训练器不需要窗口、MockDalamud、
/// 也不需要 RotationManager，所以这里手写一遍 setup，而不是引用那个 WinExe 工程。
///
/// 这份 setup 与场景漂了会变成"训练/验证两个世界"：`BardEpisode` 在跑之前核对
/// `DeclaredActionCount`，`--eval` 的结果必须能对得上模拟器里的同一条跑道（见设计文档的验证一节）。
/// </summary>
public static class TrainingWorld
{
    /// <summary>玩家在队伍里的 ObjectId（与模拟器一致）。</summary>
    public const ulong PartyMemberObjectId = 1;

    /// <summary>主目标 ObjectId（与模拟器一致）。</summary>
    public const ulong MainTargetObjectId = 7;

    /// <summary>训练跑道等级。</summary>
    public const byte Level = 100;

    private const uint DummyHp = 10_000;

    private static readonly Lazy<string> TableHash =
        new(() => MechanicsProfileHash.Compute(SimulatedActionSpecs.BardDefaults));

    // profile 只读一次（`Lazy` 保证并发 `Create` 不会各读一份）；`_allowResearch` 由 `Configure`
    // 在启动时写一次、之后只读——`Parallel.For` 里读一个 bool 不需要同步。
    private static readonly Lazy<MechanicsProfileManifest> ProfileLazy =
        new(() => MechanicsProfileManifest.Load(ProfilePath));

    private static bool _allowResearch;

    /// <summary>机制 profile 的**源路径**（与 `Assets/benchmark-profile.json` 同法：不依赖输出目录）。</summary>
    public static string ProfilePath => Path.Combine(
        RepositoryRoot.Find(), "test", "AEAssist4.Simulation", "Profiles", "brd-research-7x-l100.json");

    /// <summary>boss 时间轴目录的**源路径**（`Schedules/*.json`，一个 boss 一份；同 profile 的读法）。</summary>
    public static string SchedulesDirectory => Path.Combine(
        RepositoryRoot.Find(), "test", "AEAssist4.Simulation", "Schedules");

    /// <summary>当前机制 profile：技能表仍是 `BardDefaults`，profile 只记录证据与未确认项。</summary>
    public static MechanicsProfileManifest Profile => ProfileLazy.Value;

    /// <summary>
    /// 训练器启动时核一次机制 profile：打印"这份 profile 是什么"，再按 <paramref name="allowResearch"/>
    /// 决定是否放行未确认机制。**哈希不匹配一律失败**，连研究模式也不放行——那时 profile 描述的
    /// 已经不是代码里这张表，未确认项也失去了指向。
    /// </summary>
    public static void Configure(bool allowResearch)
    {
        _allowResearch = allowResearch;
        var profile = Profile;
        Console.WriteLine(
            $"mechanics profile: {profile.Id} deployable={profile.Deployable} unresolved={profile.Unresolved.Count} tableHash={TableHash.Value}");
        profile.RequireDeployable(TableHash.Value, allowResearch);
    }

    /// <summary>
    /// 铺一条从零开始、单目标的跑道。
    /// <para>
    /// `pullReady = true`（默认）：**GCD 就绪**，等价于"开打那一刻"——真机开怪时 GCD 是转好的，
    /// 起手第一步（预铺 DoT / 第一发填充）就该在这一拍打出去。
    /// </para>
    /// <para>
    /// `pullReady = false`：GCD 铺成"刚打出去"（旧跑道，与模拟器 `SetupCombatRun` 同形）。
    /// 它让第一帧就有插槽窗口，但代价是**开打瞬间被凭空罚了 2.5 秒**：policy-only 的第一发 GCD
    /// 永远落在 2500ms，而起手 plan 的第一步（GCD 步）会在这 2.5 秒里把步骤预算烧光、被 Skip 掉
    /// ——`--opener=3g100` 在旧跑道上会静默退化成"没有起手"。opener 对照必须用 pull 跑道。
    /// </para>
    /// </summary>
    public static SimulatedCombatWorld Create(bool pullReady = true, long? gcdDurationMs = null)
    {
        // 每次建世界都核：这是训练/评测的唯一入口，profile 漂了必须在这里停，
        // 而不是等读数异常再有人怀疑"机制口径换了"。
        Profile.RequireDeployable(TableHash.Value, _allowResearch);

        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(Level);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        // B6 fidelity：把日志那场的 GCD 喂进世界；默认 null 保持 2500ms。
        if (gcdDurationMs is { } gcd)
            world.SetGcdDurationMs(gcd);
        // 药水：`SimulatedActionSpecs.BardPotion` 那唯一一份共享 spec（1500ms 动画锁 + 状态 49 的
        // ×1.10/30s 增伤 + 270 秒 HQ 复唱），并把"用户配了这瓶药"铺进去——帧上的药水条目声明的
        // CanonicalId 是 0，靠 `SetPotionItemId` 解析出物品 id，解析不出就报 Unavailable
        //（失败形状是"不吃药"而不是"吃错药"）。与 `BardScenarioController` 的两条铺法同一份。
        world.DeclareRange([.. SimulatedActionSpecs.BardDefaults, SimulatedActionSpecs.BardPotion]);
        world.SetPotionItemId(SimulatedActionSpecs.BardPotionItemId);
        world.DeclareGaugeRules([.. SimulatedActionSpecs.BardGaugeRules]);
        world.DeclareDamageModifiers([.. SimulatedActionSpecs.BardDamageModifiers]);
        world.DeclareRateModifiers([.. SimulatedActionSpecs.BardRateModifiers]);
        world.DeclarePotencyScalings([.. SimulatedActionSpecs.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. SimulatedActionSpecs.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. SimulatedActionSpecs.BardHitScalings]);
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter);
        world.SetUserTargetObservation(TargetObservationOrigin.User, MainTargetObjectId, CombatEntityCategory.Hostile);
        world.SetEntities([Friendly(PartyMemberObjectId), Hostile(MainTargetObjectId, Vector3.Zero, "Training Dummy")]);
        world.SetParty([
            new PartyMemberSnapshot(1, PartyMemberObjectId, JobId.Bard, Level, 100, 100, 10_000, 10_000, false)
            {
                Role = JobRole.RangedDps,
                PositionYalms = Vector3.Zero,
                FacingRadians = 0f,
                HitboxRadiusYalms = 0.5f,
                IsCasting = false,
                CastActionId = null,
                CastRemainingMs = null,
                IsTargetable = true
            },
            new PartyMemberSnapshot(2, 2, JobId.WhiteMage, Level, 100, 100, 10_000, 10_000, false)
            {
                Role = JobRole.Healer,
                PositionYalms = new(0f, 0f, 5f),
                FacingRadians = 0f,
                HitboxRadiusYalms = 0.5f,
                IsCasting = false,
                CastActionId = null,
                CastRemainingMs = null,
                IsTargetable = true
            }
        ]);
        world.SetCurrentTarget(MainTargetObjectId);
        // 队伍抽象：队友 3 倍于自己、每 120 秒的第 5~30 秒翻倍（`SimulatedPartySpec` 说明了为什么
        // 必须有这一层——只算自己时"叠爆发"只值 0.3%）。模拟器那条跑道铺同一份，两边的读数才对得上。
        world.DeclareParty(SimulatedPartySpec.Default);
        // 无歌、灵魂之声 0、诗心 0：与 `--combat-run` 相同，覆盖"无歌恢复"那条起手分支。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        // 旧跑道才把 GCD 铺成"刚打出去"；pull 跑道让 GCD 组不存在（= 转好），第一拍就能出手。
        if (!pullReady)
            world.PutOnRecast(SimulatedActionSpecs.BardDefaults[0].ActionId, 0);
        world.ClearSubmissionCounters();
        return world;
    }

    private static SimEntity Friendly(ulong id) => new(
        new EntitySnapshot(id, 1, CombatEntityCategory.Friendly, Vector3.Zero, 0, 0, null, null, null, null,
            true, false, false, null, DummyHp, DummyHp, null, null, null)
        {
            IsBoss = false,
            ShieldPercent = 0
        },
        "SimPlayer");

    private static SimEntity Hostile(ulong id, Vector3 position, string name) => new(
        new EntitySnapshot(id, 1, CombatEntityCategory.Hostile, position, 1, 0, null, null, null, null,
            true, true, false, true, DummyHp, DummyHp, null, null, null)
        {
            IsBoss = id == MainTargetObjectId,
            ShieldPercent = 0
        },
        name);
}
