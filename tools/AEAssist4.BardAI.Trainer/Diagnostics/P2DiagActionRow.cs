using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>Q1 的按动作行：施放次数（参考 vs 策略）与威力贡献（直接伤害、DoT 分列；DoT 仅 CausticBite / Stormbite）。</summary>
/// <param name="Action">动作名（<see cref="BardAction"/>）。</param>
/// <param name="RefCasts">参考施放次数。</param>
/// <param name="PolicyCasts">策略施放意图次数（ref-102 全部副本合计）。</param>
/// <param name="RefDirectPotency">参考直接伤害威力（SourceId = 动作 id）。</param>
/// <param name="PolicyDirectPotency">策略直接伤害威力。</param>
/// <param name="RefDotPotency">参考 DoT 威力（SourceId = 状态 id）。</param>
/// <param name="PolicyDotPotency">策略 DoT 威力。</param>
public sealed record P2DiagActionRow(
    string Action,
    int RefCasts,
    int PolicyCasts,
    double RefDirectPotency,
    double PolicyDirectPotency,
    double RefDotPotency,
    double PolicyDotPotency);

