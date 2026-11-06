using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.BardAI.Trainer.Pi0;

namespace AEAssist4.BardAI.Trainer.Diagnostics;

/// <summary>Q1 按动作汇总：把参考与策略的施放次数、按 SourceId 威力合成 <see cref="P2DiagActionRow"/>，只保留有任一非零读数的动作。</summary>
public static class P2DiagActionTable
{
    /// <summary>构建按动作表（动作顺序 = <see cref="BardAction"/> 枚举序）。</summary>
    public static IReadOnlyList<P2DiagActionRow> Build(
        IReadOnlyDictionary<BardAction, int> refCasts,
        IReadOnlyDictionary<BardAction, int> policyCasts,
        IReadOnlyDictionary<uint, double> refBySource,
        IReadOnlyDictionary<uint, double> policyBySource)
    {
        var rows = new List<P2DiagActionRow>();
        foreach (var action in Enum.GetValues<BardAction>())
        {
            var rc = refCasts.GetValueOrDefault(action);
            var pc = policyCasts.GetValueOrDefault(action);
            var rd = 0d;
            var pd = 0d;
            if (Pi0Candidates.TryGameId(action, out var gameId))
            {
                rd = refBySource.GetValueOrDefault(gameId);
                pd = policyBySource.GetValueOrDefault(gameId);
            }

            var rdot = 0d;
            var pdot = 0d;
            var status = DotStatusOf(action);
            if (status is { } statusId)
            {
                rdot = refBySource.GetValueOrDefault(statusId);
                pdot = policyBySource.GetValueOrDefault(statusId);
            }

            if (rc == 0 && pc == 0 && rd == 0 && pd == 0 && rdot == 0 && pdot == 0)
                continue;
            rows.Add(new P2DiagActionRow(action.ToString(), rc, pc, rd, pd, rdot, pdot));
        }

        return rows;
    }

    // 带 DoT 的动作及其状态 id（与 BardDamageModel 的 DoT 结算同源）。
    private static uint? DotStatusOf(BardAction action) => action switch
    {
        BardAction.CausticBite => BardStatusIds.CausticBite,
        BardAction.Stormbite => BardStatusIds.Stormbite,
        _ => null,
    };
}

