using AEAssist4.Trust.EncounterSdk.Packs;

namespace AEAssist4.TrustScriptGen.Generate;

/// <summary>
/// 14 分区剧本包静态路由表：确保每个 BossModReborn 模块精确归属至唯一剧本包并映射至标准分类。
/// </summary>
public static class PackRouter
{
    /// <summary>剧本包元数据定义。</summary>
    public readonly record struct PackSpec(
        string PackName,
        string PackId,
        string NamespaceSuffix,
        string ContentCategory,
        string DescriptionZh);

    /// <summary>全部 14 个分区剧本包的有序规范列表。</summary>
    public static readonly IReadOnlyList<PackSpec> AllPacks =
    [
        new("TrustPack.ARR.Dungeons", "trust-arr-dungeons", "ArrDungeons", "ARR Dungeons (31)", "2.0 重生之境 31 个四人本流程与 Boss 机制"),
        new("TrustPack.HW.Dungeons", "trust-hw-dungeons", "HwDungeons", "HW Dungeons (18)", "3.0 苍穹之禁城 18 个四人本流程与 Boss 机制"),
        new("TrustPack.SB.Dungeons", "trust-sb-dungeons", "SbDungeons", "SB Dungeons (15)", "4.0 红莲之狂潮 15 个四人本流程与 Boss 机制"),
        new("TrustPack.ShB.Dungeons", "trust-shb-dungeons", "ShbDungeons", "ShB Dungeons (13)", "5.0 暗影之逆焰 13 个四人本流程与 Boss 机制"),
        new("TrustPack.EW.Dungeons", "trust-ew-dungeons", "EwDungeons", "EW Dungeons (13)", "6.0 晓月之终途 13 个四人本流程与 Boss 机制"),
        new("TrustPack.DT.Dungeons", "trust-dt-dungeons", "DtDungeons", "DT Dungeons (13)", "7.0 金曦之遗辉 13 个四人本流程与 Boss 机制"),
        new("TrustPack.Ultimates", "trust-ultimates", "Ultimates", "Ultimates (8)", "全版本 8 大绝境战机制包（含跨阶段黑板追踪）"),
        new("TrustPack.Raids.ARR_SB", "trust-raids-arr-sb", "RaidsArrSb", "ARR/HW/SB Raids & Alliances", "2.0–4.0 大型任务/零式/24 人团队任务"),
        new("TrustPack.Raids.ShB_EW", "trust-raids-shb-ew", "RaidsShbEw", "ShB/EW Raids & Alliances", "5.0–6.0 大型任务/零式/24 人团队任务"),
        new("TrustPack.Raids.DT", "trust-raids-dt", "RaidsDt", "DT Raids, Savage, Alliance & Chaotic", "7.0 大型任务/零式/24 人团本/灭暗黑之云/量子"),
        new("TrustPack.Trials.ARR_SB", "trust-trials-arr-sb", "TrialsArrSb", "ARR/HW/SB Trials & Extremes", "2.0–4.0 讨伐歼灭战/极神"),
        new("TrustPack.Trials.ShB_DT", "trust-trials-shb-dt", "TrialsShbDt", "ShB/EW/DT Trials, Extremes & Unreals", "5.0–7.0 讨伐歼灭战/极神/幻巧战"),
        new("TrustPack.DeepDungeons", "trust-deep-dungeons", "DeepDungeons", "Deep Dungeons, Variant & Criterion", "深层迷宫/多变迷宫/异闻迷宫"),
        new("TrustPack.Special", "trust-special", "Special", "Foray, Quest, Hunt, FATE, MaskedCarnivale & Global", "探索区域/主线剧情战/狩猎/FATE/青魔假面/全局")
    ];

    /// <summary>按资料片与内容分类路由到 14 分区剧本包名。</summary>
    public static string RoutePackName(string expansion, string category)
    {
        if (string.Equals(category, "Dungeon", StringComparison.OrdinalIgnoreCase))
        {
            return expansion switch
            {
                "RealmReborn" => "TrustPack.ARR.Dungeons",
                "Heavensward" => "TrustPack.HW.Dungeons",
                "Stormblood" => "TrustPack.SB.Dungeons",
                "Shadowbringers" => "TrustPack.ShB.Dungeons",
                "Endwalker" => "TrustPack.EW.Dungeons",
                "Dawntrail" => "TrustPack.DT.Dungeons",
                _ => "TrustPack.Special"
            };
        }

        if (string.Equals(category, "Ultimate", StringComparison.OrdinalIgnoreCase))
            return "TrustPack.Ultimates";

        if (category is "DeepDungeon" or "Criterion" or "Variant")
            return "TrustPack.DeepDungeons";

        if (category is "Raid" or "Savage" or "Alliance" or "Chaotic" or "Quantum" or "Advanced")
        {
            return expansion switch
            {
                "RealmReborn" or "Heavensward" or "Stormblood" => "TrustPack.Raids.ARR_SB",
                "Shadowbringers" or "Endwalker" => "TrustPack.Raids.ShB_EW",
                "Dawntrail" => "TrustPack.Raids.DT",
                _ => "TrustPack.Special"
            };
        }

        if (category is "Trial" or "Extreme" or "Unreal")
        {
            return expansion switch
            {
                "RealmReborn" or "Heavensward" or "Stormblood" => "TrustPack.Trials.ARR_SB",
                "Shadowbringers" or "Endwalker" or "Dawntrail" => "TrustPack.Trials.ShB_DT",
                _ => "TrustPack.Special"
            };
        }

        return "TrustPack.Special";
    }

    /// <summary>将 BossModReborn 分类映射到 SDK <see cref="TrustEncounterCategory"/>。</summary>
    public static TrustEncounterCategory MapSdkCategory(string category) => category switch
    {
        "Dungeon" => TrustEncounterCategory.DungeonBoss,
        "Trial" or "Extreme" or "Unreal" => TrustEncounterCategory.Trial,
        "Raid" or "Alliance" => TrustEncounterCategory.Raid,
        "Savage" or "Chaotic" or "Quantum" or "Advanced" => TrustEncounterCategory.Savage,
        "Ultimate" => TrustEncounterCategory.Ultimate,
        "DeepDungeon" or "Criterion" or "Variant" => TrustEncounterCategory.DeepDungeon,
        _ => TrustEncounterCategory.FieldOperation
    };

    /// <summary>按包名查询元数据规范。</summary>
    public static PackSpec GetSpec(string packName)
    {
        foreach (var p in AllPacks)
        {
            if (string.Equals(p.PackName, packName, StringComparison.Ordinal))
                return p;
        }
        return AllPacks[^1];
    }
}
