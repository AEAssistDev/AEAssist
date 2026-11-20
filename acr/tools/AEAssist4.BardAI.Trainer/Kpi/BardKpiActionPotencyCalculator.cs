using System.Globalization;
using AEAssist.ACR.BardAI.Valuation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 执行侧累积（审计面）：把 scene trace 里每一个**成功提交**的动作按
/// <see cref="BardActionDef.BasePotency"/> 累加，逐动作分列。它回答的是「这一场按了多少有效输出」，
/// 不是「这一场打了多少伤害」——不含 DoT 跳伤、增伤 / 暴击 / 直击、AoE 溅射，也不含分档加成
/// （绝峰箭只按基础档 140 计）。世界结算侧的对应读数是 <see cref="EpisodeResult.DirectPotency"/> /
/// <see cref="EpisodeResult.TotalPotency"/>；两者分开，才能看出「KPI 转正但威力不成立」是执行量变了
/// 还是结算口径变了。
/// </summary>
internal static class BardKpiActionPotencyCalculator
{
    internal static void Calculate(BardKpiInput input, BardKpiCalculator.Draft draft)
    {
        var potency = new double[BardActions.Defs.Length];
        var casts = new int[BardActions.Defs.Length];
        var total = 0d;
        var known = 0;
        var unknown = 0;

        foreach (var entry in input.Trace)
        {
            if (!BardActions.TryFindByCanonicalId(entry.ActionId, out var action))
            {
                unknown++;
                continue;
            }

            var value = BardActions.Of(action).BasePotency;
            potency[(int)action] += value;
            casts[(int)action]++;
            total += value;
            known++;
        }

        var detail = string.Create(
            CultureInfo.InvariantCulture,
            $"casts={known} unknown={unknown} basis=base-potency");
        draft.AddMetric(BardKpiMetric.Measured(
            "action-potency", BardKpiDirection.Report, total, "potency", detail));

        for (var index = 0; index < potency.Length; index++)
        {
            if (casts[index] == 0)
                continue;
            draft.AddAction("action-potency", BardActions.Defs[index].Key.Value, potency[index], "potency");
        }
    }
}
