using System;
using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练用的战斗跑道。与 `BardScenarioController.SetupCombatRun` 同一份铺法（单目标、满级、无歌、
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

    /// <summary>
    /// 第二个敌对落点（双 boss 副本才铺）。与 <see cref="MainTargetObjectId"/> 平级、独立的实体。
    ///
    /// <para>
    /// 它存在的理由是 m2s：那份副本是两个 boss 交替上场，日志里 22.8 % 的诗人施法落在**另一个
    /// boss** 上（20 份 parse 共 7591 发里 1731 发）。单目标重放把这些全算在主 boss 头上，
    /// 于是"这个 DoT 挂在谁身上"根本表达不出来。
    /// </para>
    /// <para>
    /// 只有确认打在第二个 boss 上的施法才落这里。`party` 那个分类里混着"第二个 boss"与
    /// "小怪"，把小怪也丢到第二落点会让严格 cast 从 93.8 % 掉到 76.6 %——小怪本该打主 boss。
    /// `ClassifyTarget` 能分出 `boss2`，所以只把 `boss2` 挪过来。
    /// </para>
    /// </summary>
    public const ulong SecondaryTargetObjectId = 8;

    /// <summary>
    /// 小怪的落点（有 add 的副本才铺）。与主目标、第二 boss 平级、独立的实体。
    ///
    /// <para>
    /// 它存在的理由是不许「为了匹配把 add 合并为 boss」：m2s 里
    /// 三条 DoT 施法（`7406`/`7407`/`3560`）按桶是 `boss=276 / boss2=257 / party=52`，而 `party`
    /// 那 52 发回原始 `events.jsonl` 按 `targetID` 符号重数后是 309 条全正 id（`dotNeg=0`）
    /// ⇒ 全是真实小怪，一条环境哨兵都没有。若把它们合并进主 boss，
    /// 正是判据点名禁止的"合并"。
    /// </para>
    /// <para>
    /// 只有单目标 DoT 施加（`7406`/`7407`/`3560`）在 `party` 桶里才落这里。 其余 `party`
    /// 敌对动作不挪：`party` 还混着环境落点（负 targetID 的 AoE 哨兵），而 AoE 动作打小怪本身
    /// 就该由主目标代表——"不猜"这条经验仍然适用，这里只对不可能有 AoE 落点的
    /// 单目标 DoT 动作开这个口。
    /// </para>
    /// </summary>
    public const ulong AddTargetObjectId = 9;

    /// <summary>
    /// 小怪落点的全部格子（3 个）。索引 0 就是 <see cref="AddTargetObjectId"/>。
    ///
    /// <para>
    /// 为什么要三格而不是一格。 60 份 parse 的小怪 DoT 窗口按 actor 集中度：最强的 1 个覆盖
    /// 83.6 %、前 2 个 96.7 %、前 3 个 100 %。只有一格时剩下 16.4 % 要么丢掉（判据欠账），
    /// 要么塞进同一格（add 之间互相合并）。三格把这件事做到结构与日志同形：
    /// 每份 parse 里窗口最多的前三个 actor 各占一格，剩下的才如实留在残差里。
    /// </para>
    /// <para>
    /// 三格是上界而不是常数：`Create` 的 `addSlots` 决定实际铺几个，没有小怪的日志铺 0 个。
    /// </para>
    /// </summary>
    public static readonly ulong[] AddTargetObjectIds = [9, 10, 11];

    /// <summary>训练跑道等级。</summary>
    public const byte Level = 100;

    private const uint DummyHp = 10_000;

    private static readonly Lazy<string> TableHash =
        new(() => MechanicsProfileHash.Compute(BardActionTable.BardDefaults));

    // profile 只读一次（`Lazy` 保证并发 `Create` 不会各读一份）；`_allowResearch` 由 `Configure`
    // 在启动时写一次、之后只读——`Parallel.For` 里读一个 bool 不需要同步。
    private static readonly Lazy<MechanicsProfileManifest> ProfileLazy =
        new(() => MechanicsProfileManifest.Load(ProfilePath, BardJobPack.FactsHashValue));

    private static bool _allowResearch;

    /// <summary>机制 profile 路径（宿主 SDK 导出的 `fixtures/Profiles`，由构建期复制进输出的 `host-fixtures/`）。</summary>
    public static string ProfilePath => Path.Combine(
        RepositoryRoot.HostProfilesDirectory, "brd-research-7x-l100.json");

    /// <summary>boss 时间轴目录（`host-fixtures/Schedules/*.json`，一个 boss 一份；同 profile 的读法）。</summary>
    public static string SchedulesDirectory => RepositoryRoot.HostSchedulesDirectory;

    /// <summary>当前机制 profile：技能表仍是 `BardDefaults`，profile 只记录证据与未确认项。</summary>
    public static MechanicsProfileManifest Profile => ProfileLazy.Value;

    /// <summary>
    /// 训练器启动时核一次机制 profile：打印"这份 profile 是什么"，再按 <paramref name="allowResearch"/>
    /// 决定是否放行未确认机制。哈希不匹配一律失败，连研究模式也不放行——那时 profile 描述的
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
    /// `pullReady = true`（默认）：GCD 就绪，等价于"开打那一刻"——真机开怪时 GCD 是转好的，
    /// 起手第一步（预铺 DoT / 第一发填充）就该在这一拍打出去。
    /// </para>
    /// <para>
    /// `pullReady = false`：GCD 铺成"刚打出去"（旧跑道，与模拟器 `SetupCombatRun` 同形）。
    /// 它让第一帧就有插槽窗口，但代价是开打瞬间被凭空罚了 2.5 秒：policy-only 的第一发 GCD
    /// 永远落在 2500ms，而起手 plan 的第一步（GCD 步）会在这 2.5 秒里把步骤预算烧光、被 Skip 掉
    /// ——`--opener=3g100` 在旧跑道上会静默退化成"没有起手"。opener 对照必须用 pull 跑道。
    /// </para>
    /// </summary>
    /// <param name="secondTarget">
    /// 是否多铺一个敌对落点（<see cref="SecondaryTargetObjectId"/>）。默认 false：绝大多数跑道是单目标，
    /// 多一个敌对实体会改掉"敌人数量"这类事实，从而改掉所有读它的机制。只有双 boss 副本的重放传 true。
    /// </param>
    /// <param name="addTarget">
    /// 是否多铺一个小怪落点（<see cref="AddTargetObjectId"/>）。默认 false，理由同上：多一个敌对实体
    /// 会改掉"敌人数量"这类事实。只有确实有 add 目标 DoT 施法的重放传 true。
    /// </param>
    /// <param name="addSlots">
    /// 铺几个小怪落点（0–3，见 <see cref="AddTargetObjectIds"/>）。0 与 `addTarget: false` 等价。
    /// 由重放按"这份日志里有多少个不同的小怪 actor 真被打过 DoT"决定。
    /// </param>
    public static SimulatedCombatWorld Create(
        bool pullReady = true,
        long? gcdDurationMs = null,
        bool secondTarget = false,
        bool addTarget = false,
        int addSlots = 0,
        SimulatedPartySpec? party = null,
        uint? skillSpeed = null,
        BardLockProfileKind lockProfile = BardLockProfileKind.Default)
    {
        // 每次建世界都核：这是训练/评测的唯一入口，profile 漂了必须在这里停，
        // 而不是等读数异常再有人怀疑"机制口径换了"。
        Profile.RequireDeployable(TableHash.Value, _allowResearch);

        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(Level);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        // 技能速度：必须在 `DeclareRange` 之前落地，`Declare` 只给"复唱仍等于 2500 基准"的 GCD
        // 改写复唱。不传时（null）世界保持 2500ms 与 1.0 DoT 速度，读数逐位不变。
        if (skillSpeed is { } speed)
            world.SetSkillSpeed(speed);
        // 保真度：把日志那场的 GCD 喂进世界；默认 null 保持 2500ms。
        if (gcdDurationMs is { } gcd)
            world.SetGcdDurationMs(gcd);
        // 药水：`BardActionTable.BardPotion` 那唯一一份共享 spec（1500ms 动画锁 + 状态 49 的
        // ×1.10/30s 增伤 + 270 秒 HQ 复唱），并把"用户配了这瓶药"铺进去——帧上的药水条目声明的
        // CanonicalId 是 0，靠 `SetPotionItemId` 解析出物品 id，解析不出就报 Unavailable
        //（失败形状是"不吃药"而不是"吃错药"）。与 `BardScenarioController` 的两条铺法同一份。
        // 攻击锁档位：默认档与 `BardActionTable.BardDefaults` 是同一份表；压力档只改锁值。
        // 表哈希仍按默认表算（`TableHash`），所以换档位不会改机制 profile 的门禁。
        world.DeclareRange([.. BardJobWorld.ActionsForLockProfile(lockProfile), BardActionTable.BardPotion]);
        world.SetPotionItemId(BardActionTable.BardPotionItemId);
        world.DeclareGaugeRules([.. BardActionTable.BardGaugeRules]);
        world.DeclareDamageModifiers([.. BardActionTable.BardDamageModifiers]);
        world.DeclareRateModifiers([.. BardActionTable.BardRateModifiers]);
        world.DeclarePotencyScalings([.. BardActionTable.BardPotencyScalings]);
        world.DeclareLinearPotencyScalings([.. BardActionTable.BardLinearPotencyScalings]);
        world.DeclareHitScalings([.. BardActionTable.BardHitScalings]);
        world.SetEncounter(SimulatedCombatWorld.DefaultEncounter);
        world.SetUserTargetObservation(TargetObservationOrigin.User, MainTargetObjectId, CombatEntityCategory.Hostile);
        world.SetEntities(Entities(secondTarget, addTarget, addSlots));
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
        // `party` 非空时换成调用方声明的相位（`party-follow`：支援窗跟着应对轴的爆发时段走）。
        world.DeclareParty(party ?? SimulatedPartySpec.Default);
        // 无歌、灵魂之声 0、诗心 0：与 `--combat-run` 相同，覆盖"无歌恢复"那条起手分支。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        // 旧跑道才把 GCD 铺成"刚打出去"；pull 跑道让 GCD 组不存在（= 转好），第一拍就能出手。
        if (!pullReady)
            world.PutOnRecast(BardActionTable.BardDefaults[0].ActionId, 0);
        world.ClearSubmissionCounters();
        return world;
    }

    /// <summary>
    /// 这条跑道铺哪些实体。落点按需叠加：主目标永远有，第二 boss 与小怪各自可独立打开。
    /// 顺序固定（友善 → 主 → 第二 boss → 小怪），因为 `SetEntities` 的顺序会影响"敌人数量"之外的
    /// 一些读数（例如取第一个敌对做默认目标），固定顺序让三条组合之间没有额外差异。
    /// </summary>
    private static SimEntity[] Entities(bool secondTarget, bool addTarget, int addSlots = 0)
    {
        var entities = new List<SimEntity>(7) { Friendly(PartyMemberObjectId), Hostile(MainTargetObjectId, Vector3.Zero, "Training Dummy") };
        if (secondTarget)
            entities.Add(Hostile(SecondaryTargetObjectId, new Vector3(0f, 0f, 5f), "Training Dummy 2"));
        // `addTarget: true` 且没给 `addSlots` 时至少铺一格——旧调用点（以及只传布尔的那条路）
        // 行为逐位不变；新调用点用 `addSlots` 精确说要几格。
        var slots = addTarget ? Math.Clamp(addSlots <= 0 ? 1 : addSlots, 1, AddTargetObjectIds.Length) : Math.Clamp(addSlots, 0, AddTargetObjectIds.Length);
        for (var index = 0; index < slots; index++)
        {
            entities.Add(Hostile(
                AddTargetObjectIds[index],
                new Vector3(0f, 0f, 10f + (index * 5f)),
                index == 0 ? "Training Add" : $"Training Add {index + 1}"));
        }

        return [.. entities];
    }

    private static SimEntity Friendly(ulong id) => new(
        new EntitySnapshot(id, 1, CombatEntityCategory.Friendly, Vector3.Zero, 0, 0, null, null, null, null,
            true, false, false, null, DummyHp, DummyHp, null, null, null)
        {
            IsBoss = false,
            ShieldPercent = 0
        },
        "SimPlayer");

    // 场景未声明目标自身的战斗状态时保持未知，避免默认战斗跑道把倒计时目标也提前标成已进战。
    private static SimEntity Hostile(ulong id, Vector3 position, string name) => new(
        new EntitySnapshot(id, 1, CombatEntityCategory.Hostile, position, 1, 0, null, null, null, null,
            true, true, false, null, DummyHp, DummyHp, null, null, null)
        {
            IsBoss = id is MainTargetObjectId or SecondaryTargetObjectId,            ShieldPercent = 0
        },
        name);
}
