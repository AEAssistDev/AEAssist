using System;
using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 训练用的战斗跑道：单目标、满级、无歌、量谱清零，铺法与模拟器 <c>BardScenarioController.SetupCombatRun</c> 相同
/// （只是不经过 Simulator 工程）。铺法漂了训练与验证就成了两个世界，所以这里必须与 <c>--combat-run</c> 对齐。
/// </summary>
public static class TrainingWorld
{
    /// <summary>玩家在队伍里的 ObjectId（与模拟器一致）。</summary>
    public const ulong PartyMemberObjectId = 1;

    /// <summary>主目标 ObjectId（与模拟器一致）。</summary>
    public const ulong MainTargetObjectId = 7;

    /// <summary>第二个敌对落点（双 boss 副本才铺），与主目标平级、独立；只有确认打在第二个 boss 上的施法才落这里。</summary>
    public const ulong SecondaryTargetObjectId = 8;

    /// <summary>小怪落点（有 add 的副本才铺），与主目标平级、独立；只接单目标 DoT 施加，不把小怪合并进主 boss。</summary>
    public const ulong AddTargetObjectId = 9;

    /// <summary>小怪落点的全部格子（3 个，索引 0 即 <see cref="AddTargetObjectId"/>）；实际铺几个由 <see cref="Create"/> 的 <c>addSlots</c> 决定。</summary>
    public static readonly ulong[] AddTargetObjectIds = [9, 10, 11];

    /// <summary>训练跑道等级。</summary>
    public const byte Level = 100;

    private const uint DummyHp = 10_000;

    private static readonly Lazy<string> TableHash =
        new(() => MechanicsProfileHash.Compute(BardActionTable.BardDefaults));

    // profile 只读一次；_allowResearch 由 Configure 在启动时写一次、之后只读（并行读一个 bool 不需要同步）。
    private static readonly Lazy<MechanicsProfileManifest> ProfileLazy =
        new(() => MechanicsProfileManifest.Load(ProfilePath, BardJobPack.FactsHashValue));

    private static bool _allowResearch;

    /// <summary>机制 profile 路径（宿主 SDK 导出的 fixtures/Profiles，构建期复制进输出的 host-fixtures/）。</summary>
    public static string ProfilePath => Path.Combine(
        RepositoryRoot.HostProfilesDirectory, "brd-research-7x-l100.json");

    /// <summary>boss 时间轴目录（host-fixtures/Schedules/*.json，一个 boss 一份）。</summary>
    public static string SchedulesDirectory => RepositoryRoot.HostSchedulesDirectory;

    /// <summary>当前机制 profile：技能表仍是 <c>BardDefaults</c>，profile 只记录证据与未确认项。</summary>
    public static MechanicsProfileManifest Profile => ProfileLazy.Value;

    /// <summary>
    /// 启动时核一次机制 profile：打印身份，再按 <paramref name="allowResearch"/> 决定是否放行未确认机制。
    /// 哈希不匹配一律失败——连研究模式也不放行，此时 profile 描述的已不是代码里这张表。
    /// </summary>
    public static void Configure(bool allowResearch)
    {
        _allowResearch = allowResearch;
        var profile = Profile;
        Console.WriteLine(
            $"mechanics profile: {profile.Id} deployable={profile.Deployable} unresolved={profile.Unresolved.Count} tableHash={TableHash.Value}");
        profile.RequireDeployable(TableHash.Value, allowResearch);
    }

    /// <summary>铺一条从零开始、单目标的跑道；每次建世界都先核机制 profile。</summary>
    /// <param name="pullReady">
    /// true（默认）= GCD 就绪，等价于开打那一刻，起手第一拍就能出手；false = GCD 铺成"刚打出去"
    /// （与模拟器 <c>SetupCombatRun</c> 同形），开打瞬间被凭空罚掉一格 GCD。起手对照必须用 pull 跑道。
    /// </param>
    /// <param name="secondTarget">是否多铺一个敌对落点（<see cref="SecondaryTargetObjectId"/>）；多一个敌对实体会改掉"敌人数量"这类事实。</param>
    /// <param name="addTarget">是否多铺一个小怪落点（<see cref="AddTargetObjectId"/>），理由同上。</param>
    /// <param name="addSlots">铺几个小怪落点（0–3，见 <see cref="AddTargetObjectIds"/>）；0 与 <c>addTarget = false</c> 等价。</param>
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
        Profile.RequireDeployable(TableHash.Value, _allowResearch);

        var world = new SimulatedCombatWorld();
        world.Reset();
        world.SetPlayerLevel(Level);
        world.SetCombatStats(SimulatedCombatStats.Level100Base);
        // 技能速度必须在 DeclareRange 之前落地：Declare 只改写"复唱仍等于 2500 基准"的 GCD。
        if (skillSpeed is { } speed)
            world.SetSkillSpeed(speed);
        if (gcdDurationMs is { } gcd)
            world.SetGcdDurationMs(gcd);
        // 药水随动作表声明；帧上的药水条目 CanonicalId 是 0，靠 SetPotionItemId 解析，解析不出就当没吃药。
        // 锁档位只改锁值，表哈希仍按默认表算，换档位不影响机制 profile 门禁。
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
        // 队伍抽象与模拟器同一份：非空时换成调用方声明的相位（party-follow 跟应对轴走）。
        world.DeclareParty(party ?? SimulatedPartySpec.Default);
        // 无歌、灵魂之声 0、诗心 0：与 --combat-run 相同，覆盖"无歌恢复"那条起手分支。
        world.SetGauge(new JobGaugePayload(JobGaugeKind.Bard, 1, default(BardGauge)));
        // 旧跑道才把 GCD 铺成"刚打出去"；pull 跑道让 GCD 组不存在（= 转好）。
        if (!pullReady)
            world.PutOnRecast(BardActionTable.BardDefaults[0].ActionId, 0);
        world.ClearSubmissionCounters();
        return world;
    }

    /// <summary>
    /// 这条跑道铺哪些实体（主目标永远有；第二 boss 与小怪各自可独立打开）。
    /// 顺序固定（友善 → 主 → 第二 boss → 小怪），因为 SetEntities 的顺序会影响默认目标之类的读数。
    /// </summary>
    private static SimEntity[] Entities(bool secondTarget, bool addTarget, int addSlots = 0)
    {
        var entities = new List<SimEntity>(7) { Friendly(PartyMemberObjectId), Hostile(MainTargetObjectId, Vector3.Zero, "Training Dummy") };
        if (secondTarget)
            entities.Add(Hostile(SecondaryTargetObjectId, new Vector3(0f, 0f, 5f), "Training Dummy 2"));
        // addTarget: true 且没给 addSlots 时至少铺一格，只传布尔的老调用点行为不变。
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

    // 场景未声明目标自身的战斗状态时保持未知，避免默认跑道把倒计时目标提前标成已进战。
    private static SimEntity Hostile(ulong id, Vector3 position, string name) => new(
        new EntitySnapshot(id, 1, CombatEntityCategory.Hostile, position, 1, 0, null, null, null, null,
            true, true, false, null, DummyHp, DummyHp, null, null, null)
        {
            IsBoss = id is MainTargetObjectId or SecondaryTargetObjectId,
            ShieldPercent = 0
        },
        name);
}
