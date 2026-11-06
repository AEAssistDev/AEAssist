using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 的候选集合。类下标 = <see cref="BardAction"/> 枚举值；oGCD 车道另有 NONE 类（下标 = <see cref="NoneIndex"/>）。
/// 掩码是 64 位位图。合法性只看世界：<c>IsReady</c>（含时间轴锁行动）+ 场景禁用判据。
/// AoE 标签的动作排除（计划 §0：≥3 目标的 AoE 不进候选域）。
/// </summary>
public static class Pi0Candidates
{
    /// <summary>NONE 类的下标（紧接在动作之后）。</summary>
    public static readonly int NoneIndex = BardActions.Count;

    /// <summary>类总数 = 动作数 + NONE。</summary>
    public static readonly int ClassCount = BardActions.Count + 1;

    /// <summary>NONE 类的位。</summary>
    public static readonly ulong NoneBit = 1UL << BardActions.Count;

    /// <summary>第 <paramref name="index"/> 类的位。</summary>
    public static ulong Bit(int index) => 1UL << index;

    /// <summary>动作的游戏技能 id（模拟技能表）；表外返回 false。</summary>
    public static bool TryGameId(BardAction action, out uint gameId)
    {
        ref readonly var def = ref BardActions.Of(action);
        return SimulatedActionSpecs.TryGetBardActionId(def.Key.Value, out gameId);
    }

    /// <summary>动作是否进入候选域（按当前进程口径 <see cref="AoeHandlingScope.Current"/>）。</summary>
    public static bool IsEligible(BardAction action) => IsEligible(action, AoeHandlingScope.Current);

    /// <summary>
    /// 动作是否进入候选域。<see cref="AoeHandling.SingleTargetUniform"/>：AoE 动作按单体处理，只要模拟技能表有游戏 id 即可进入；
    /// <see cref="AoeHandling.Excluded"/>：AoE 动作排除（旧 π₀ 行为）。两种口径下都要求模拟技能表有游戏 id。
    /// </summary>
    public static bool IsEligible(BardAction action, AoeHandling mode)
    {
        ref readonly var def = ref BardActions.Of(action);
        if (mode == AoeHandling.Excluded && (def.Tags & BardActionTag.Aoe) != 0)
            return false;
        return TryGameId(action, out _);
    }

    /// <summary>
    /// 当前世界、给定车道的合法候选掩码。oGCD 车道恒含 NONE。
    /// <paramref name="blocked"/> 为场景禁用判据（null = 不禁用，用于数据集重放）。
    /// </summary>
    public static ulong MaskFor(SimulatedCombatWorld world, Pi0Lane lane, Func<BardAction, bool>? blocked = null)
    {
        ArgumentNullException.ThrowIfNull(world);
        var want = lane == Pi0Lane.Gcd ? ActionKind.Gcd : ActionKind.Ogcd;
        ulong mask = 0;
        for (var index = 0; index < BardActions.Count; index++)
        {
            var action = (BardAction)index;
            ref readonly var def = ref BardActions.Of(action);
            if (def.Kind != want || !IsEligible(action))
                continue;
            if (blocked is not null && blocked(action))
                continue;
            if (TryGameId(action, out var gameId) && world.IsReady(gameId))
                mask |= Bit(index);
        }

        if (lane == Pi0Lane.Ogcd)
            mask |= NoneBit;
        return mask;
    }

    /// <summary>把重放行里的游戏动作 id 映射到 <see cref="BardAction"/>；表外返回 false。</summary>
    public static bool TryActionOf(long gameActionId, out BardAction action)
    {
        action = default;
        if (gameActionId is <= 0 or > uint.MaxValue)
            return false;
        return SimulatedActionSpecs.TryGetBardActionKey((uint)gameActionId, out var key)
               && BardActions.TryParseKey(key, out action);
    }
}

