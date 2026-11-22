using AEAssist4.JobPack;
using AEAssist4.JobPack.Bard;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一次结算的乘区：增伤倍率 + 暴击/直击的发动率与倍率。DoT 快照就是这四个数的拷贝。
/// </summary>
internal readonly record struct PriorityDamageSnapshot(
    // 增伤倍率（含队伍支援窗）。
    double Multiplier,
    // 暴击发动率。
    double CriticalHitRate,
    // 直击发动率。
    double DirectHitRate);

/// <summary>
/// 只用**观测到的状态窗口**算乘区：给多目标 DoT 的额外宿主取它自己那一份快照。
///
/// <para>
/// 为什么需要它：世界按宿主各锁一份 DoT 快照（<c>RuntimeFor</c> 在施加那一刻拍下增伤与发动率），
/// 而两处 DoT 通常是两次不同时刻的施加——主目标那份模型自己算得出来，另一份的开始时刻模型并不知道
/// （时间轴 没有目标列）。状态时间轴里有那段窗口的起点，于是"那一刻的乘区"可以按观测窗口复算：
/// 增伤逐条查在不在场（同一个 id、同一个层数公式），发动率逐条加，末尾乘队伍支援窗。
/// </para>
///
/// <para>
/// 它只服务真实回放的保真对账；搜索那侧没有观测时间轴，用模型自己的前向状态。
/// 带条件的修正项不在这里判（诗人的四条增伤、三条发动率都没有条件），遇到就跳过并在报告里写明。
/// </para>
/// </summary>
internal sealed class PriorityObservedDamage
{
    private readonly PriorityObservedTimeline _observed;
    private readonly PriorityModelProfile _profile;
    private readonly IReadOnlyList<SimulatedDamageModifier> _damageModifiers;
    private readonly IReadOnlyList<SimulatedRateModifier> _rateModifiers;

    /// <summary>按观测时间轴与口径造一份乘区计算器。</summary>
    /// <param name="observed">观测到的状态窗口。</param>
    /// <param name="profile">这场战斗的口径（基准发动率、队伍支援窗）。</param>
    public PriorityObservedDamage(PriorityObservedTimeline observed, PriorityModelProfile profile)
        : this(observed, profile, BardActionTable.BardDamageModifiers, BardActionTable.BardRateModifiers)
    {
    }

    /// <summary>显式注入修正项（单元测试用）。</summary>
    public PriorityObservedDamage(
        PriorityObservedTimeline observed,
        PriorityModelProfile profile,
        IReadOnlyList<SimulatedDamageModifier> damageModifiers,
        IReadOnlyList<SimulatedRateModifier> rateModifiers)
    {
        _observed = observed ?? throw new ArgumentNullException(nameof(observed));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
        _damageModifiers = damageModifiers ?? [];
        _rateModifiers = rateModifiers ?? [];
    }

    /// <summary>这一刻的乘区。</summary>
    /// <param name="atMs">绝对时刻。</param>
    public PriorityDamageSnapshot At(long atMs)
    {
        var multiplier = 1d;
        for (var index = 0; index < _damageModifiers.Count; index++)
        {
            var modifier = _damageModifiers[index];
            if (modifier.Condition is not null)
                continue;
            if (modifier.StatusId == 0)
            {
                multiplier *= modifier.Multiplier;
                continue;
            }

            if (!TryStacks(modifier.StatusId, atMs, out var stacks))
                continue;
            multiplier *= modifier.Multiplier + modifier.PerStackBonus * Math.Max(1, stacks);
        }

        multiplier *= _profile.PartySupportMultiplier(atMs);

        var critical = _profile.CriticalHitRate;
        var direct = _profile.DirectHitRate;
        for (var index = 0; index < _rateModifiers.Count; index++)
        {
            var modifier = _rateModifiers[index];
            if (!_observed.Windows(modifier.Condition.StatusId, TrainingWorld.PartyMemberObjectId).Any(window => window.IsActiveAt(atMs)))
                continue;
            critical += modifier.CriticalHitRateBonus;
            direct += modifier.DirectHitRateBonus;
        }

        return new PriorityDamageSnapshot(
            multiplier,
            Math.Clamp(critical, 0, 1),
            Math.Clamp(direct, 0, 1));
    }

    // 这条状态这一刻在玩家身上挂着吗？挂着就给出层数（没按层数生效的记 1）。
    private bool TryStacks(uint statusId, long atMs, out int stacks)
    {
        var windows = _observed.Windows(statusId, TrainingWorld.PartyMemberObjectId);
        for (var index = 0; index < windows.Count; index++)
        {
            if (!windows[index].IsActiveAt(atMs))
                continue;
            stacks = windows[index].Stacks;
            return true;
        }

        stacks = 0;
        return false;
    }
}
