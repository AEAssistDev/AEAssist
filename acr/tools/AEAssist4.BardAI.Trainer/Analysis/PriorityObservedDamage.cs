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
/// 只用观测到的状态窗口算乘区：世界按宿主各锁一份 DoT 快照（施加那一刻的增伤与发动率），
/// 多目标 DoT 的额外宿主那份模型自己推不出来（时间轴没有目标列），于是按观测窗口的起点复算那一刻的乘区。
/// 只服务真实回放的保真对账；带条件的修正项跳过（诗人的四条增伤、三条发动率都没有条件）。
/// </summary>
internal sealed class PriorityObservedDamage
{
    private readonly PriorityObservedTimeline _observed;
    private readonly PriorityModelProfile _profile;
    private readonly IReadOnlyList<SimulatedDamageModifier> _damageModifiers = BardActionTable.BardDamageModifiers;
    private readonly IReadOnlyList<SimulatedRateModifier> _rateModifiers = BardActionTable.BardRateModifiers;

    /// <param name="observed">观测到的状态窗口。</param>
    /// <param name="profile">这场战斗的口径（基准发动率、队伍支援窗）。</param>
    public PriorityObservedDamage(PriorityObservedTimeline observed, PriorityModelProfile profile)
    {
        _observed = observed ?? throw new ArgumentNullException(nameof(observed));
        _profile = profile ?? throw new ArgumentNullException(nameof(profile));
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
