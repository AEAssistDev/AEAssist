using AEAssist4.BardAI.Trainer.Search;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>一条轴（一个集）的 20 副本验收读数：配对读数 + G1/G2/G3 三判。</summary>
/// <param name="Set">集名。</param>
/// <param name="Copies">副本数。</param>
/// <param name="Readings">配对读数（候选 = 表策略，对手 = 贪心）。</param>
/// <param name="Match">复用 <see cref="SelfPlayJudge"/> 的 G1–G3 判决（G4 由整份 hard set 单独判）。</param>
/// <param name="DamageGate">
/// G2 在本报告里的口径：决策逐位相同时记 skip（同一串决策打出的伤害必然相同，判负零信息），
/// 真有分歧时才要求 `median ΔDamage &gt; 0` 且与 Δ期望伤害同号。
/// </param>
internal sealed record PriorityTableSetReading(
    string Set,
    int Copies,
    PrioritySetEval Readings,
    SelfPlayMatch Match,
    PriorityDamageGate DamageGate);

/// <summary>表策略一侧对 G2 的三态判定。</summary>
/// <param name="Status">`pass` / `fail` / `skip`。</param>
/// <param name="Detail">一句读数依据。</param>
internal sealed record PriorityDamageGate(string Status, string Detail)
{
    /// <summary>是否构成门禁失败（skip 不算失败）。</summary>
    public bool Failed => string.Equals(Status, "fail", StringComparison.Ordinal);
}

/// <summary>G4 的读数：hard set 每个硬点的 Δ威力，以及整体判决（任一点为负即 fail）。</summary>
/// <param name="Path">hard set 路径。</param>
/// <param name="Observations">逐硬点读数。</param>
/// <param name="Verdict">判决。</param>
internal sealed record PriorityTableHardSetReading(
    string Path,
    IReadOnlyList<HardSetObservation> Observations,
    GateVerdict Verdict);

/// <summary>
/// 一次 `search table` 的完整读数：学习过程、学出的表、三轴 20 副本、G4、耗时与结论。
/// 结论只有两种，且必须由四道门与"无显著为负"共同推出——报告不允许先写结论再挑读数。
/// </summary>
/// <param name="Options">本次参数（复现口径）。</param>
/// <param name="TablePath">表实际落盘路径。</param>
/// <param name="TableHash">表 JSON 的 SHA-256（同一张表两次跑必须相同）。</param>
/// <param name="Search">学习过程读数（含学习期的注入命中账）。</param>
/// <param name="Sets">三轴读数。</param>
/// <param name="HardSet">G4 读数；没有 hard set 时为 null（skipped）。</param>
/// <param name="Elapsed">总耗时（学习 + 验收 + 落盘）。</param>
/// <param name="Proposable">是否判"可提案"。</param>
/// <param name="Notes">结论的逐条依据（英文短句，报告里逐行列出）。</param>
internal sealed record PriorityTableReport(
    PriorityTableOptions Options,
    string TablePath,
    string TableHash,
    PriorityTableSearchOutcome Search,
    IReadOnlyList<PriorityTableSetReading> Sets,
    PriorityTableHardSetReading? HardSet,
    TimeSpan Elapsed,
    bool Proposable,
    IReadOnlyList<string> Notes);
