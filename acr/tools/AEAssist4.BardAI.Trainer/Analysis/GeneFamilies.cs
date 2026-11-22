using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 动作键 / 动作 → <see cref="GeneFamily"/> 的唯一判据，以及报告表头用的族定义文本。
///
/// <para>
/// 判据只读包内的静态事实（`BardActions.Defs` 的标签与种类、基础威力），不读世界、不读 ledger，
/// 所以同一份 ledger 在任何一次运行里聚出同一批模式。判据顺序写死在 <see cref="Of(BardAction)"/> 里：
/// 歌 → DoT → 爆发开关 → proc → 减伤 → 有威力的 oGCD → 其余 GCD → 认不出。
/// </para>
/// </summary>
internal static class GeneFamilies
{
    /// <summary>族的名字（模式键与报告表格用；英文，进 C# 字面量）。</summary>
    public static string Name(GeneFamily family) => family switch
    {
        GeneFamily.None => "none",
        GeneFamily.Song => "song",
        GeneFamily.Dot => "dot",
        GeneFamily.Buff => "buff",
        GeneFamily.Proc => "proc",
        GeneFamily.DamageOgcd => "damage-ogcd",
        GeneFamily.FillerGcd => "filler-gcd",
        GeneFamily.Defensive => "defensive",
        _ => "other"
    };

    /// <summary>一个动作属于哪个族。</summary>
    public static GeneFamily Of(BardAction action)
    {
        ref readonly var def = ref BardActions.Of(action);
        var tags = def.Tags;
        if ((tags & BardActionTag.Song) != 0)
            return GeneFamily.Song;
        if ((tags & (BardActionTag.Dot | BardActionTag.DotRefresh)) != 0)
            return GeneFamily.Dot;
        if ((tags & (BardActionTag.BurstBuff | BardActionTag.BurstCooldown)) != 0)
            return GeneFamily.Buff;
        if ((tags & BardActionTag.Proc) != 0)
            return GeneFamily.Proc;
        if ((tags & BardActionTag.Defensive) != 0)
            return GeneFamily.Defensive;
        if (def.Kind == ActionKind.Ogcd && def.BasePotency > 0f)
            return GeneFamily.DamageOgcd;
        if (def.Kind == ActionKind.Gcd)
            return GeneFamily.FillerGcd;
        return GeneFamily.Other;
    }

    /// <summary>ledger 里的动作键属于哪个族；`idle` 是 <see cref="GeneFamily.None"/>，认不出的键是 other。</summary>
    public static GeneFamily OfKey(string key)
    {
        if (string.Equals(key, "idle", StringComparison.Ordinal))
            return GeneFamily.None;
        return BardActions.TryParseKey(key, out var action) ? Of(action) : GeneFamily.Other;
    }

    /// <summary>动作键 → 包内动作；`idle` 与认不出的键返回 false。</summary>
    public static bool TryResolve(string key, out BardAction action)
    {
        action = default;
        if (string.Equals(key, "idle", StringComparison.Ordinal))
            return false;
        return BardActions.TryParseKey(key, out action);
    }
}
