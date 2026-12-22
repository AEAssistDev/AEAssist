using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.Trust.EncounterSdk;

namespace AEAssist4.Trust;

/// <summary>副本自动刷本入口模式（解耦于具体副本拓扑清单）。</summary>
public enum DutyEntryMode : byte
{
    /// <summary>亲信战友（5.0+ 可升级队员池）。</summary>
    Trust = 0,

    /// <summary>剧情辅助器（2.0–7.x 固定剧情 NPC 阵容）。</summary>
    DutySupport = 1,

    /// <summary>常规任务搜索器（支持解限/同步/最低品级等）。</summary>
    DutyFinder = 2
}

/// <summary>亲信战友 NPC 编队策略。</summary>
public enum TrustRosterStrategy : byte
{
    /// <summary>均衡练级：优先补齐与队伍平均等级差距最大的队员。</summary>
    BalancedLeveling = 0,

    /// <summary>最低等级优先：按等级升序挑选可用队员。</summary>
    LowestLevelFirst = 1,

    /// <summary>固定编队：按用户指定的队员 ID 列表排布。</summary>
    FixedRoster = 2
}

/// <summary>副本战利品自动掷骰策略。</summary>
public enum TrustLootRule : byte
{
    /// <summary>可需求则需求，否则贪婪。</summary>
    NeedThenGreed = 0,

    /// <summary>全部贪婪。</summary>
    GreedOnly = 1,

    /// <summary>全部放弃。</summary>
    PassAll = 2,

    /// <summary>不自动掷骰。</summary>
    Ignore = 3
}

/// <summary>进本前装备修理策略。</summary>
public enum TrustRepairMode : byte
{
    /// <summary>关闭自动修理。</summary>
    Disabled = 0,

    /// <summary>仅使用暗物质自修。</summary>
    SelfDarkMatter = 1,

    /// <summary>仅找附近修理 NPC 交互修理。</summary>
    NpcRepair = 2,

    /// <summary>优先暗物质自修，不可用时回退修理 NPC。</summary>
    SelfThenNpc = 3
}

/// <summary>按等级段自动切换目标副本的规则项。</summary>
[Serializable]
public sealed class LevelBandDutyRule
{
    /// <summary>适用最低玩家等级（含）。</summary>
    public int MinLevel { get; set; } = 1;

    /// <summary>适用最高玩家等级（含）。</summary>
    public int MaxLevel { get; set; } = 100;

    /// <summary>目标副本地图 TerritoryId（与 1 Territory = 1 JSON 清单绑定）。</summary>
    public uint TerritoryId { get; set; }

    /// <summary>目标副本 ContentFinderCondition 行 ID（0 时从清单补全）。</summary>
    public uint ContentFinderConditionId { get; set; }

    /// <summary>可选副本标识键（如 sastasha / worqor-zormor）。</summary>
    public string DutyKey { get; set; } = string.Empty;

    /// <summary>判断指定玩家等级是否命中本等级段。</summary>
    public bool MatchesLevel(int playerLevel) => playerLevel >= MinLevel && playerLevel <= MaxLevel;

    /// <summary>规范化字段范围与空字符串。</summary>
    public void Normalize()
    {
        MinLevel = Math.Clamp(MinLevel, 1, 100);
        MaxLevel = Math.Clamp(MaxLevel, MinLevel, 100);
        DutyKey ??= string.Empty;
    }
}

/// <summary>用户刷本方案（三层正交配置之第 1 层：入口、编队、战备、消耗品、开箱与退本策略）。</summary>
[Serializable]
public sealed class DutyRunPlan
{
    /// <summary>默认方案标识。</summary>
    public const string DefaultPlanId = "default";

    /// <summary>方案唯一标识。</summary>
    public string PlanId { get; set; } = DefaultPlanId;

    /// <summary>方案显示名（ASCII 键或用户自定义名）。</summary>
    public string DisplayName { get; set; } = "default-plan";

    /// <summary>副本入口模式（亲信战友 / 剧情辅助器 / 任务搜索器）。</summary>
    public DutyEntryMode EntryMode { get; set; } = DutyEntryMode.DutySupport;

    /// <summary>亲信战友编队策略（仅 <see cref="DutyEntryMode.Trust"/> 生效）。</summary>
    public TrustRosterStrategy RosterStrategy { get; set; } = TrustRosterStrategy.BalancedLeveling;

    /// <summary>固定亲信编队成员 ID 列表（仅 <see cref="TrustRosterStrategy.FixedRoster"/> 生效）。</summary>
    public List<byte> FixedTrustMemberIds { get; set; } = [];

    /// <summary>按等级段自动切本规则表（自上而下首条命中生效）。</summary>
    public List<LevelBandDutyRule> LevelBandRules { get; set; } = [];

    /// <summary>目标刷本次数（0 表示无限循环直至手动停止）。</summary>
    public int TargetRunCount { get; set; }

    /// <summary>任务搜索器：解除人数限制（解限）。</summary>
    public bool UnrestrictedParty { get; set; }

    /// <summary>任务搜索器：同步等级。</summary>
    public bool LevelSync { get; set; }

    /// <summary>任务搜索器：最低装等同步。</summary>
    public bool MinimalItemLevel { get; set; }

    /// <summary>任务搜索器：关闭超越之力。</summary>
    public bool SilenceEcho { get; set; }

    /// <summary>战利品自动掷骰规则。</summary>
    public TrustLootRule LootRule { get; set; } = TrustLootRule.NeedThenGreed;

    /// <summary>进本前自动装备当前职业最强装备。</summary>
    public bool AutoEquipRecommendedGear { get; set; } = true;

    /// <summary>装备自动修理模式。</summary>
    public TrustRepairMode RepairMode { get; set; } = TrustRepairMode.SelfThenNpc;

    /// <summary>触发修理的耐久度百分比阈值（1–99）。</summary>
    public int RepairThresholdPercent { get; set; } = 20;

    /// <summary>寻找修理 NPC 的最大水平搜索半径（雅尔姆）。</summary>
    public float NpcRepairSearchRangeYalms { get; set; } = 50f;

    /// <summary>进本前自动精炼已满精炼度装备的魔晶石。</summary>
    public bool AutoExtractMateria { get; set; }

    /// <summary>自动使用的食物物品 ID（0 表示不吃食物）。</summary>
    public uint FoodItemId { get; set; }

    /// <summary>食物是否优先使用 HQ 版本。</summary>
    public bool FoodHighQuality { get; set; } = true;

    /// <summary>食物剩余秒数低于此值时补吃。</summary>
    public int FoodRefreshRemainingSec { get; set; } = 300;

    /// <summary>自动使用的精炼药物品 ID（0 表示关闭）。</summary>
    public uint SpiritbondPotionItemId { get; set; }

    /// <summary>自动使用的军票经验卷轴物品 ID（0 表示关闭）。</summary>
    public uint CompanyExpScrollItemId { get; set; }

    /// <summary>是否脱战自动沿地面走过去开启副本宝箱（严禁瞬移）。</summary>
    public bool OpenChests { get; set; } = true;

    /// <summary>搜索并走向宝箱的最大水平范围（雅尔姆）。</summary>
    public float OpenChestRangeYalms { get; set; } = 25f;

    /// <summary>通关后等待拾取/结算的退本延迟（秒）。</summary>
    public float ExitDutyDelaySec { get; set; } = 5f;

    /// <summary>持续无进展触发优雅退本重排的防卡死超时（秒）。</summary>
    public float StuckAbortTimeoutSec { get; set; } = 180f;

    /// <summary>是否自动跳过可跳过的副本过场动画。</summary>
    public bool AutoSkipCutscene { get; set; } = true;

    /// <summary>转换为任务搜索器排本选项值类型。</summary>
    public DutyQueueOptions ToDutyQueueOptions() => new(
        UnrestrictedParty: UnrestrictedParty,
        MinimalItemLevel: MinimalItemLevel,
        SilenceEcho: SilenceEcho,
        LevelSync: LevelSync,
        ExplorerMode: false,
        LootRule: (byte)LootRule);

    /// <summary>规范化全部参数范围与集合空引用。</summary>
    public void Normalize()
    {
        PlanId = string.IsNullOrWhiteSpace(PlanId) ? DefaultPlanId : PlanId.Trim();
        DisplayName = string.IsNullOrWhiteSpace(DisplayName) ? PlanId : DisplayName.Trim();
        FixedTrustMemberIds ??= [];
        LevelBandRules ??= [];
        for (var i = 0; i < LevelBandRules.Count; i++)
        {
            LevelBandRules[i] ??= new LevelBandDutyRule();
            LevelBandRules[i].Normalize();
        }

        TargetRunCount = Math.Max(0, TargetRunCount);
        RepairThresholdPercent = Math.Clamp(RepairThresholdPercent, 1, 99);
        NpcRepairSearchRangeYalms = float.IsFinite(NpcRepairSearchRangeYalms)
            ? Math.Clamp(NpcRepairSearchRangeYalms, 5f, 100f)
            : 50f;
        FoodRefreshRemainingSec = Math.Clamp(FoodRefreshRemainingSec, 30, 1800);
        OpenChestRangeYalms = float.IsFinite(OpenChestRangeYalms)
            ? Math.Clamp(OpenChestRangeYalms, 3f, 60f)
            : 25f;
        ExitDutyDelaySec = float.IsFinite(ExitDutyDelaySec)
            ? Math.Clamp(ExitDutyDelaySec, 0f, 30f)
            : 5f;
        StuckAbortTimeoutSec = float.IsFinite(StuckAbortTimeoutSec)
            ? Math.Clamp(StuckAbortTimeoutSec, 30f, 600f)
            : 180f;
    }
}

/// <summary>2D 战术雷达与 3D 贴地指引界面配置。</summary>
[Serializable]
public sealed class RadarUiSettings
{
    /// <summary>是否启用 2D 战术雷达浮窗（默认关闭，遵守宿主浮窗默认关闭约定）。</summary>
    public bool Enabled { get; set; }

    /// <summary>雷达朝向模式（正北朝上 / 镜头朝上）。</summary>
    public RadarOrientationMode Orientation { get; set; } = RadarOrientationMode.NorthUp;

    /// <summary>雷达缩放倍率（0.5–3.0）。</summary>
    public float ZoomScale { get; set; } = 1.0f;

    /// <summary>是否开启 3D 贴地指引（仅渲染最终落点与紧急撤离线）。</summary>
    public bool ShowWorld3DOverlay { get; set; } = true;

    /// <summary>是否显示走廊局部可行走位图墙体轮廓。</summary>
    public bool ShowCorridorWalls { get; set; } = true;

    /// <summary>是否显示队友引导意图向量与协同三态配色。</summary>
    public bool ShowAllyIntentVectors { get; set; } = true;

    /// <summary>规范化雷达参数。</summary>
    public void Normalize()
    {
        ZoomScale = float.IsFinite(ZoomScale) ? Math.Clamp(ZoomScale, 0.5f, 3.0f) : 1.0f;
    }
}

/// <summary>高难队友协同 SRD 参数与几何安全裕度配置。</summary>
[Serializable]
public sealed class CoopSettings
{
    /// <summary>硬安全裕度 ε（默认 0.25y，对齐 FFXIV 0y 质点判定）。</summary>
    public float SafetyMarginYalms { get; set; } = 0.25f;

    /// <summary>贴边软安全裕度（默认 0.75y）。</summary>
    public float SoftMarginYalms { get; set; } = 0.75f;

    /// <summary>网络与快照缓冲时长 τ_snapshot（默认 0.45s）。</summary>
    public float SnapshotCushionSec { get; set; } = 0.45f;

    /// <summary>SRD 预备滑步提前窗（默认 1.0s）。</summary>
    public float SrdAlertLeadSec { get; set; } = 1.0f;

    /// <summary>FallbackEvade 迟滞锁时长（默认 0.4s）。</summary>
    public float SrdHysteresisSec { get; set; } = 0.4f;

    /// <summary>队友反向逼近时的额外提前余量（默认 0.3s）。</summary>
    public float ReverseApproachExtraMarginSec { get; set; } = 0.3f;

    /// <summary>反向逼近有效逃生速率下限 v_min（默认 1.5y/s）。</summary>
    public float MinEffectiveEscapeSpeedYalmsPerSec { get; set; } = 1.5f;

    /// <summary>移动落点到达死区（0.25~0.40y，默认 0.30y）。</summary>
    public float ArrivalDeadbandYalms { get; set; } = MovementArbiter.DefaultArrivalDeadbandYalms;

    /// <summary>强制按高难真人模式运行（即使队伍中存在 NPC 也禁用 NpcOracleGoal）。</summary>
    public bool ForceHumanPartyMode { get; set; }

    /// <summary>规范化全部几何与协同数值边界。</summary>
    public void Normalize()
    {
        SafetyMarginYalms = float.IsFinite(SafetyMarginYalms) ? Math.Clamp(SafetyMarginYalms, 0.10f, 1.5f) : 0.25f;
        SoftMarginYalms = float.IsFinite(SoftMarginYalms)
            ? Math.Clamp(SoftMarginYalms, SafetyMarginYalms, 3.0f)
            : 0.75f;
        SnapshotCushionSec = float.IsFinite(SnapshotCushionSec) ? Math.Clamp(SnapshotCushionSec, 0.15f, 1.5f) : 0.45f;
        SrdAlertLeadSec = float.IsFinite(SrdAlertLeadSec) ? Math.Clamp(SrdAlertLeadSec, 0.2f, 3.0f) : 1.0f;
        SrdHysteresisSec = float.IsFinite(SrdHysteresisSec) ? Math.Clamp(SrdHysteresisSec, 0.1f, 2.0f) : 0.4f;
        ReverseApproachExtraMarginSec = float.IsFinite(ReverseApproachExtraMarginSec)
            ? Math.Clamp(ReverseApproachExtraMarginSec, 0f, 1.5f)
            : 0.3f;
        MinEffectiveEscapeSpeedYalmsPerSec = float.IsFinite(MinEffectiveEscapeSpeedYalmsPerSec)
            ? Math.Clamp(MinEffectiveEscapeSpeedYalmsPerSec, 0.5f, 6.0f)
            : 1.5f;
        ArrivalDeadbandYalms = float.IsFinite(ArrivalDeadbandYalms)
            ? Math.Clamp(ArrivalDeadbandYalms, MovementArbiter.MinArrivalDeadbandYalms, MovementArbiter.MaxArrivalDeadbandYalms)
            : MovementArbiter.DefaultArrivalDeadbandYalms;
    }

    /// <summary>投影为混合求解器值配置 <see cref="SolverConfig"/>。</summary>
    public SolverConfig ToSolverConfig() => SolverConfig.Default with
    {
        SafetyMarginYalms = SafetyMarginYalms,
        SoftMarginYalms = SoftMarginYalms,
        SnapshotCushionSec = SnapshotCushionSec,
        ArrivalDeadbandYalms = ArrivalDeadbandYalms
    };

    /// <summary>将用户自定义协同参数叠加到自动解析的 <see cref="PartyModeProfile"/> 上。</summary>
    public PartyModeProfile ApplyToProfile(in PartyModeProfile baseProfile)
    {
        var effective = ForceHumanPartyMode ? PartyModeProfile.HumanPartyPreset : baseProfile;
        return effective with
        {
            SrdAlertLeadSec = SrdAlertLeadSec,
            SrdSnapshotCushionSec = SnapshotCushionSec,
            SrdHysteresisSec = SrdHysteresisSec,
            ReverseApproachExtraMarginSec = ReverseApproachExtraMarginSec,
            MinEffectiveEscapeSpeedYalmsPerSec = MinEffectiveEscapeSpeedYalmsPerSec
        };
    }
}

/// <summary>
/// 副本自动导航与机制避险模块顶层持久化配置模型（由宿主根配置 <c>Configuration</c> 挂载）。
/// </summary>
[Serializable]
public sealed class TrustSettings
{
    /// <summary>内置攻略流派标识：Game8。</summary>
    public const string StrategyProfileGame8 = "Game8";

    /// <summary>内置攻略流派标识：莫古力（Moogle）。</summary>
    public const string StrategyProfileMoogle = "Moogle";

    /// <summary>内置攻略流派标识：野队一套（WildUnified）。</summary>
    public const string StrategyProfileWildUnified = "WildUnified";

    /// <summary>内置攻略流派标识：欧美服（NaPf）。</summary>
    public const string StrategyProfileNaPf = "NaPf";

    /// <summary>是否启用 Trust 自动导航与避险模块。</summary>
    public bool Enabled { get; set; }

    /// <summary>是否启用 v2 双轨异步高精度战术求解器（默认开启；关闭时回退同步混合求解器）。</summary>
    public bool AsyncSolverEnabled { get; set; } = true;

    /// <summary>网络往返冗余上限（毫秒，默认 150ms，归一化时硬钳制在 [0, 150] 区间）。</summary>
    public float NetworkLatencyCapMs { get; set; } = LatencyBudgetModel.DefaultNetworkRttMs;

    /// <summary>当前激活的绝本/高难攻略流派标识（默认 Game8，支持 Game8 / Moogle / WildUnified / NaPf）。</summary>
    public string ActiveStrategyProfileId { get; set; } = StrategyProfileGame8;

    /// <summary>是否允许 Trust 避险与运动会规划器按 PONR 自动预约冲刺（默认开启）。</summary>
    public bool AutoSprintEnabled { get; set; } = true;

    /// <summary>是否启用时间轴 63s 跨阶段冲刺预留硬锁（默认开启，防止非致命走位挥霍冲刺）。</summary>
    public bool SprintReservationEnabled { get; set; } = true;

    /// <summary>当前激活的刷本方案 ID。</summary>
    public string ActiveRunPlanId { get; set; } = DutyRunPlan.DefaultPlanId;

    /// <summary>全部用户刷本方案列表。</summary>
    public List<DutyRunPlan> RunPlans { get; set; } = [];

    /// <summary>2D 战术雷达与 3D 贴地指引配置。</summary>
    public RadarUiSettings Radar { get; set; } = new();

    /// <summary>高难协同 SRD 与安全裕度参数。</summary>
    public CoopSettings Coop { get; set; } = new();

    /// <summary>用户自定义副本清单目录覆盖路径（空串表示使用默认目录）。</summary>
    public string CustomManifestDirectory { get; set; } = string.Empty;

    /// <summary>按副本模块键（如 <c>ucob</c>/<c>fru</c>/<c>top</c>）独立持久化的多攻略选择与机制选项覆写。</summary>
    public Dictionary<string, EncounterStrategySelection> EncounterStrategies { get; set; } = new(StringComparer.OrdinalIgnoreCase);

    /// <summary>反序列化后的空值兜底与范围归一化。</summary>
    public TrustSettings Normalize()
    {
        RunPlans ??= [];
        for (var i = RunPlans.Count - 1; i >= 0; i--)
        {
            if (RunPlans[i] is null)
                RunPlans.RemoveAt(i);
            else
                RunPlans[i].Normalize();
        }

        if (RunPlans.Count == 0)
            RunPlans.Add(CreateDefaultRunPlan());

        ActiveRunPlanId ??= string.Empty;
        if (!RunPlans.Exists(p => string.Equals(p.PlanId, ActiveRunPlanId, StringComparison.Ordinal)))
            ActiveRunPlanId = RunPlans[0].PlanId;

        Radar ??= new RadarUiSettings();
        Radar.Normalize();

        Coop ??= new CoopSettings();
        Coop.Normalize();

        NetworkLatencyCapMs = float.IsFinite(NetworkLatencyCapMs)
            ? Math.Clamp(NetworkLatencyCapMs, 0f, LatencyBudgetModel.MaxNetworkRttMs)
            : LatencyBudgetModel.DefaultNetworkRttMs;
        ActiveStrategyProfileId = NormalizeStrategyProfileId(ActiveStrategyProfileId);

        CustomManifestDirectory ??= string.Empty;
        NormalizeEncounterStrategies();
        return this;
    }

    /// <summary>获取指定副本模块键的生效攻略选择（已配置独立方案则返回其副本，否则回落全局攻略流派）。</summary>
    public EncounterStrategySelection GetEffectiveSelection(string? moduleKey)
    {
        if (!string.IsNullOrWhiteSpace(moduleKey)
            && EncounterStrategies is not null
            && EncounterStrategies.TryGetValue(moduleKey.Trim(), out var saved)
            && saved is not null)
        {
            var effective = saved.Clone();
            if (string.IsNullOrWhiteSpace(effective.PresetId))
                effective.PresetId = NormalizeStrategyProfileId(ActiveStrategyProfileId);
            return effective;
        }

        return new EncounterStrategySelection
        {
            PresetId = NormalizeStrategyProfileId(ActiveStrategyProfileId)
        };
    }

    /// <summary>获取或创建指定副本模块键的可变持久化攻略选择条目（供 UI 与命令修改后保存）。</summary>
    public EncounterStrategySelection GetOrCreateEncounterSelection(string moduleKey)
    {
        if (string.IsNullOrWhiteSpace(moduleKey))
            throw new ArgumentException("ModuleKey must not be empty.", nameof(moduleKey));

        EncounterStrategies ??= new Dictionary<string, EncounterStrategySelection>(StringComparer.OrdinalIgnoreCase);
        var trimmedKey = moduleKey.Trim();
        if (!EncounterStrategies.TryGetValue(trimmedKey, out var existing) || existing is null)
        {
            existing = new EncounterStrategySelection();
            EncounterStrategies[trimmedKey] = existing;
        }

        return existing.Normalize();
    }

    /// <summary>清除指定副本模块键的独立攻略覆写，恢复默认攻略。</summary>
    public bool ResetEncounterStrategy(string? moduleKey)
    {
        if (string.IsNullOrWhiteSpace(moduleKey) || EncounterStrategies is null)
            return false;

        return EncounterStrategies.Remove(moduleKey.Trim());
    }

    private void NormalizeEncounterStrategies()
    {
        var normalized = new Dictionary<string, EncounterStrategySelection>(StringComparer.OrdinalIgnoreCase);
        if (EncounterStrategies is not null)
        {
            foreach (var kv in EncounterStrategies)
            {
                if (string.IsNullOrWhiteSpace(kv.Key) || kv.Value is null)
                    continue;

                var trimmedKey = kv.Key.Trim();
                normalized[trimmedKey] = kv.Value.Normalize();
            }
        }

        EncounterStrategies = normalized;
    }

    /// <summary>将流派标识规范化为内置标准名称（兼容 <c>wild-unified</c>/<c>na-pf</c> 等小写别名；空串回落 Game8）。</summary>
    public static string NormalizeStrategyProfileId(string? profileId)
    {
        if (string.IsNullOrWhiteSpace(profileId))
            return StrategyProfileGame8;

        var trimmed = profileId.Trim();
        return TryParseBuiltInPreset(trimmed, out var preset)
            ? preset switch
            {
                StrategyPresetKind.Moogle => StrategyProfileMoogle,
                StrategyPresetKind.WildUnified => StrategyProfileWildUnified,
                StrategyPresetKind.NaPf => StrategyProfileNaPf,
                _ => StrategyProfileGame8
            }
            : trimmed;
    }

    /// <summary>尝试将流派标识解析为 4 套内置预设枚举之一（兼容 DisplayCode 与 ProfileId 两种写法）。</summary>
    public static bool TryParseBuiltInPreset(string? profileId, out StrategyPresetKind preset)
    {
        if (string.IsNullOrWhiteSpace(profileId))
        {
            preset = StrategyPresetKind.Game8;
            return false;
        }

        var trimmed = profileId.Trim();
        if (string.Equals(trimmed, StrategyProfileGame8, StringComparison.OrdinalIgnoreCase))
        {
            preset = StrategyPresetKind.Game8;
            return true;
        }

        if (string.Equals(trimmed, StrategyProfileMoogle, StringComparison.OrdinalIgnoreCase))
        {
            preset = StrategyPresetKind.Moogle;
            return true;
        }

        if (string.Equals(trimmed, StrategyProfileWildUnified, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "wild-unified", StringComparison.OrdinalIgnoreCase))
        {
            preset = StrategyPresetKind.WildUnified;
            return true;
        }

        if (string.Equals(trimmed, StrategyProfileNaPf, StringComparison.OrdinalIgnoreCase)
            || string.Equals(trimmed, "na-pf", StringComparison.OrdinalIgnoreCase))
        {
            preset = StrategyPresetKind.NaPf;
            return true;
        }

        preset = StrategyPresetKind.Custom;
        return false;
    }

    /// <summary>获取当前激活的刷本方案（必要时自动归一化并返回首项）。</summary>
    public DutyRunPlan GetActiveRunPlan()
    {
        Normalize();
        for (var i = 0; i < RunPlans.Count; i++)
        {
            if (string.Equals(RunPlans[i].PlanId, ActiveRunPlanId, StringComparison.Ordinal))
                return RunPlans[i];
        }

        return RunPlans[0];
    }

    /// <summary>构造带默认示例等级段规则的开箱即用刷本方案。</summary>
    public static DutyRunPlan CreateDefaultRunPlan()
    {
        var plan = new DutyRunPlan
        {
            PlanId = DutyRunPlan.DefaultPlanId,
            DisplayName = "default-plan",
            EntryMode = DutyEntryMode.DutySupport,
            RosterStrategy = TrustRosterStrategy.BalancedLeveling,
            LevelBandRules =
            [
                new LevelBandDutyRule
                {
                    MinLevel = 15,
                    MaxLevel = 92,
                    TerritoryId = BuiltInDungeonCatalog.SastashaTerritoryId,
                    ContentFinderConditionId = BuiltInDungeonCatalog.SastashaConditionId,
                    DutyKey = BuiltInDungeonCatalog.SastashaDutyKey
                },
                new LevelBandDutyRule
                {
                    MinLevel = 93,
                    MaxLevel = 100,
                    TerritoryId = BuiltInDungeonCatalog.WorqorZormorTerritoryId,
                    ContentFinderConditionId = BuiltInDungeonCatalog.WorqorZormorConditionId,
                    DutyKey = BuiltInDungeonCatalog.WorqorZormorDutyKey
                }
            ]
        };
        plan.Normalize();
        return plan;
    }
}
