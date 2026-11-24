namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 模型 ledger 的一行：一次伤害结算（直伤的一发、或 DoT 的一跳）以及它乘过的每一项。
/// 逐行与世界的 <c>DiagnosticDamageEvent</c> 按 <c>(AtMs, SourceId, IsDot)</c> 对得上，所以「模型与回放差在哪」可以按行配对。
/// </summary>
internal sealed record PriorityModelLedgerEntry(
    long AtMs,
    // 直伤记动作 id，DoT 记状态 id（1200 / 1201）。
    uint SourceId,
    bool IsDot,
    // 威力（DoT 已乘 DoT 速度，与世界的 `Potency` 字段同口径）。
    double Potency,
    // 这一发乘过的增伤倍率（含队伍支援窗）。
    double Multiplier,
    // 这一发用的暴击率／直击率（快照，DoT 是施加那一刻的那份）。
    double CriticalHitRate,
    double DirectHitRate,
    double Expected);

/// <summary>
/// 模型一次跑完的结果：整场期望伤害、期末 DoT 存量、逐事件 ledger，以及收尾时的量谱状态。
///
/// <para>
/// <see cref="TotalExpectedDamage"/> 与世界的 <c>TotalExpectedDamage</c> 同口径（只含战斗结束前发生的结算）。
/// <see cref="RemainingDotExpectedDamage"/> 是最后一条决策那一刻还挂着的 DoT 往后能跳的量，它是总额的子集，
/// 不能再加一次；beam 在中间状态上把它加进评分，跑到战斗结束就只当诊断量。
/// </para>
/// </summary>
internal sealed record PriorityModelResult(
    double TotalExpectedDamage,
    double RemainingDotExpectedDamage,
    IReadOnlyList<PriorityModelLedgerEntry> Ledger,
    int SoulVoice,
    int Repertoire,
    int CodaCount,
    int ActiveSong)
{
    /// <summary>目标函数：整场期望伤害（期末存量已含在内）。</summary>
    public double Objective => TotalExpectedDamage;

    /// <summary>整场加权威力：ledger 每行的 `Potency × Multiplier` 之和，与世界的 <c>TotalWeightedPotency</c> 同口径。</summary>
    public double WeightedPotency
    {
        get
        {
            var total = 0d;
            for (var index = 0; index < Ledger.Count; index++)
                total += Ledger[index].Potency * Ledger[index].Multiplier;
            return total;
        }
    }

    /// <summary>直伤部分的期望合计（ledger 的直伤行相加）。</summary>
    public double DirectExpectedDamage
    {
        get
        {
            var total = 0d;
            for (var index = 0; index < Ledger.Count; index++)
            {
                if (!Ledger[index].IsDot)
                    total += Ledger[index].Expected;
            }

            return total;
        }
    }

    /// <summary>DoT 部分的期望合计（ledger 的 DoT 行相加）。</summary>
    public double DotExpectedDamage => TotalExpectedDamage - DirectExpectedDamage;
}
