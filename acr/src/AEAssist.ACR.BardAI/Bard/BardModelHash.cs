using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>诗人机制模型的哈希：把所有会改变规划结论的机制事实折成一个 64 位值。</summary>
/// <para>它补的是缓存键的一个失效场景：状态 / 约束 / 环境三个分量都没变、但模型本身变了（改了 Muse 的速度曲线、判定节拍、贤者减复唱的量），
/// 同一个状态下的最优分支就不同，而旧缓存会拿着一把看起来还对得上的键复用它。</para>
/// <para>三类必须进哈希：① 静态表（威力、复唱、层数、复唱组）；② 动态规则（量谱数值）；③ 结算顺序（同刻事件的相对先后）。</para>
/// <para>输入是显式参数而不是环境：<see cref="Compute(ReadOnlySpan{BardActionSpec}, GeneratedGauge, ReadOnlySpan{PlanEventKind})"/> 只认传进来的那三份东西，
/// 于是「改一个字节 → 哈希变」可直接验证；<see cref="Compute()"/> 只是从现行源取值的默认重载，两个重载共用一个实现。</para>
/// <para>浮点走 IEEE 位模式，保证同一份模型在任何区域设置下得到同一个哈希——缓存键不能因为系统语言而变。</para>
public static class BardModelHash
{
    // FNV-1a 的 64 位偏移基与质数：与 `PlannerState.ComputeCheapKey` 同一档手法（无分配的逐字节混合）。
    private const ulong FnvOffsetBasis = 1469598103934665603UL;
    private const ulong FnvPrime = 1099511628211UL;

    /// <summary>当前模型哈希：等于默认重载 <see cref="Compute()"/> 的结果。</summary>
    public static ulong Current { get; } = Compute();

    /// <summary>从此刻的现行源取值算哈希：动作表（<see cref="BardKernelActionTable.Actions"/>）、量谱规则（<see cref="GeneratedFacts.Gauge"/>）、结算序（<see cref="PlanEventOrder.KindsInOrder"/>）。</summary>
    /// <para>它是生产路径的唯一入口；测试若要验「改了模型哈希就变」请用显式参数的重载——两条路走同一个实现，测到的结论对生产同样成立。</para>
    public static ulong Compute() =>
        Compute(BardKernelActionTable.Actions, GeneratedFacts.Gauge, PlanEventOrder.KindsInOrder);

    /// <summary>从显式输入算哈希。必须是纯函数：同样的表、规则与结算序必须给出同样的值，否则「模型没变但缓存失效」与「模型变了但缓存没失效」会同时发生。</summary>
    /// <param name="actions">动作表快照（只读；本方法不持有它）。</param>
    /// <param name="gauge">量谱规则（生成事实里的那一条）。</param>
    /// <param name="settlementOrder">同刻事件的结算顺序；顺序本身就是模型的一部分。</param>
    public static ulong Compute(
        ReadOnlySpan<BardActionSpec> actions,
        GeneratedGauge gauge,
        ReadOnlySpan<PlanEventKind> settlementOrder)
    {
        ArgumentNullException.ThrowIfNull(gauge);

        var hash = FnvOffsetBasis;

        // 静态表
        foreach (var spec in actions)
        {
            hash = Mix(hash, (ulong)spec.ActionId);
            hash = Mix(hash, (ulong)spec.Kind);
            hash = Mix(hash, HashOfFloat(spec.Potency));
            hash = Mix(hash, (ulong)spec.RecastMs);
            hash = Mix(hash, (ulong)spec.Charges);
            hash = Mix(hash, (ulong)spec.RecastGroup);
            hash = Mix(hash, (ulong)spec.CastMs);
            hash = Mix(hash, (ulong)spec.AnimationLockMs);
        }

        // 动态规则
        hash = Mix(hash, (ulong)gauge.SongDurationMs);
        hash = Mix(hash, (ulong)gauge.SongCycleMs);
        hash = Mix(hash, (ulong)gauge.SongProcIntervalMs);
        hash = Mix(hash, (ulong)gauge.ProcCycleLength);
        hash = Mix(hash, (ulong)gauge.ProcSuccessesPerCycle);
        hash = Mix(hash, (ulong)gauge.SoulVoiceMax);
        hash = Mix(hash, (ulong)gauge.SoulVoicePerRepertoire);
        hash = Mix(hash, (ulong)gauge.MuseDurationMs);
        hash = Mix(hash, (ulong)gauge.MuseMaxStacks);
        hash = Mix(hash, (ulong)gauge.EthosDurationMs);
        hash = Mix(hash, (ulong)gauge.BalladRecastGroup);
        hash = Mix(hash, (ulong)gauge.BalladRecastReductionMs);
        hash = Mix(hash, (ulong)gauge.RepertoireMaxMagesBallad);
        hash = Mix(hash, (ulong)gauge.RepertoireMaxArmysPaeon);
        hash = Mix(hash, (ulong)gauge.RepertoireMaxWanderersMinuet);
        foreach (var percent in gauge.MuseSpeedPercentByStack)
            hash = Mix(hash, (ulong)percent);

        // 结算顺序：同刻事件的相对先后是契约的一部分，交换任意两类，同一份状态推演出的结果就不同。
        // 读的是传进来的这份序列（默认重载给的是 `PlanEventOrder.KindsInOrder`），而不是 `Enum.GetValues` 的声明序——否则「改契约里的序」在哈希里看不出来。
        foreach (var kind in settlementOrder)
            hash = Mix(hash, (ulong)(byte)kind);

        return hash;
    }

    /// <summary>浮点的规范表示：IEEE 位模式，与区域设置无关（同 <c>PlannerArtifactHeader</c> 口径）。</summary>
    private static ulong HashOfFloat(float value) =>
        value == 0f ? 0UL : (ulong)BitConverter.SingleToUInt32Bits(value);

    private static ulong Mix(ulong hash, ulong value)
    {
        hash ^= value;
        return unchecked(hash * FnvPrime);
    }
}
