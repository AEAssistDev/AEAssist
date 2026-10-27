using AEAssist.ACR.Shared;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.Shared.Planning.Jobs.Bard;

/// <summary>
/// 诗人机制模型的哈希：把**所有会改变规划结论的机制事实**折成一个 64 位值。
///
/// <para>
/// 它存在的理由是一个具体的失效场景：缓存键里已经有"状态 / 约束 / 环境"三个分量，
/// 但**模型本身变了**时这三个都不变。改了 Muse 的速度曲线、改了 4/5 的判定节拍、
/// 改了贤者歌减复唱的量——这些都会让同一个状态下的最优分支不同，
/// 而旧缓存会拿着一个"看起来还对得上"的键复用它。
/// </para>
/// <para>
/// <b>三类必须进哈希的东西</b>（这正是既有 <c>MechanicsProfileHash</c> 漏掉的那三类）：
/// </para>
/// <list type="number">
/// <item><description>**静态表**：动作的威力、复唱、层数、复唱组。</description></item>
/// <item><description>**动态规则**：量谱数值（Muse 曲线、判定节拍、贤者减 CD、诗心上限）。</description></item>
/// <item><description>**结算顺序**：同刻事件的相对先后。顺序变了，同一份状态推演出的结果就不同。</description></item>
/// </list>
/// <para>
/// 浮点一律走 <see cref="PlannerArtifactHeader"/> 那一档的 IEEE `X8` 表示，
/// 保证同一份模型在任何区域设置下得到同一个哈希——缓存键不能因为系统语言而变。
/// </para>
/// </summary>
public static class BardModelHash
{
    /// <summary>当前模型哈希。</summary>
    public static ulong Current { get; } = Compute();

    /// <summary>
    /// 从模型内容算出哈希。**必须是纯函数**：同样的表与规则必须给出同样的值，
    /// 否则"模型没变但缓存失效"与"模型变了但缓存没失效"会同时发生。
    /// </summary>
    public static ulong Compute()
    {
        var hash = 1469598103934665603UL;

        // ── 静态表 ──────────────────────────────────────────────────
        foreach (var spec in BardActionTable.Actions)
        {
            hash = Mix(hash, (ulong)spec.ActionId);
            hash = Mix(hash, (ulong)spec.Kind);
            hash = Mix(hash, HashOfFloat(spec.Potency));
            hash = Mix(hash, (ulong)spec.RecastMs);
            hash = Mix(hash, (ulong)spec.Charges);
            hash = Mix(hash, (ulong)spec.RecastGroup);
            hash = Mix(hash, (ulong)spec.CastMs);
            hash = Mix(hash, HashOfFloat(spec.AnimationLockMs));
        }

        // ── 动态规则 ────────────────────────────────────────────────
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.SongDurationMs);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.SongCycleMs);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.SongProcIntervalMs);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.ProcCycleLength);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.ProcSuccessesPerCycle);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.SoulVoiceMax);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.SoulVoicePerRepertoire);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.MuseDurationMs);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.MuseMaxStacks);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.EthosDurationMs);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.BalladRecastGroup);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.BalladRecastReductionMs);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.RepertoireMaxMagesBallad);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.RepertoireMaxArmysPaeon);
        hash = Mix(hash, (ulong)GeneratedFacts.Gauge.RepertoireMaxWanderersMinuet);
        foreach (var percent in GeneratedFacts.Gauge.MuseSpeedPercentByStack)
            hash = Mix(hash, (ulong)percent);

        // ── 结算顺序 ────────────────────────────────────────────────
        // 同刻事件的相对先后是契约的一部分：交换任意两类，同一份状态推演出的结果就不同。
        foreach (var kind in Enum.GetValues<PlanEventKind>())
            hash = Mix(hash, (ulong)(byte)kind);

        return hash;
    }

    /// <summary>浮点的规范表示：IEEE 位模式，与区域设置无关（同 <c>PlannerArtifactHeader</c> 口径）。</summary>
    private static ulong HashOfFloat(float value) =>
        value == 0f ? 0UL : (ulong)BitConverter.SingleToUInt32Bits(value);

    private static ulong Mix(ulong hash, ulong value)
    {
        hash ^= value;
        return unchecked(hash * 1099511628211UL);
    }
}
