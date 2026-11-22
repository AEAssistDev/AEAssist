namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 基因挖掘的动作族：只从包内动作标签与动作种类推导（不硬编码动作名单），
/// 报告表头把每个族的判据逐条写出来，所以"这条模式属于哪两个族"可以复核。
/// </summary>
internal enum GeneFamily : byte
{
    /// <summary>没有动作（贪心这一帧没出手，ledger 里记作 `idle`）。</summary>
    None = 0,

    /// <summary>切歌（`BardActionTag.Song`）。</summary>
    Song = 1,

    /// <summary>上毒 / 续毒（`Dot` 或 `DotRefresh`）。</summary>
    Dot = 2,

    /// <summary>爆发开关与团辅开关（`BurstBuff` 或 `BurstCooldown`）。</summary>
    Buff = 3,

    /// <summary>吃 proc 的 GCD（`BardActionTag.Proc`）。</summary>
    Proc = 4,

    /// <summary>有威力的能力技（oGCD 且不在上面几类里）。</summary>
    DamageOgcd = 5,

    /// <summary>填充 GCD（GCD 且不带 Dot / Proc 标签）。</summary>
    FillerGcd = 6,

    /// <summary>减伤与自愈（`BardActionTag.Defensive`）。</summary>
    Defensive = 7,

    /// <summary>认不出的动作（键不在包内动作表里，且不是 `idle`）。</summary>
    Other = 8
}
