using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// Falsified offline arm, kept ONLY as a negative-result fixture. This compiler
// was moved out of the production package after S4 door 2 measured 0.4512 x
// the production arm's objective on one runway. It must never be wired into
// BardAiRotationEntry.Create. See the S4 gate verdict in the construction doc.

/// <summary>编译步骤的语义角色。动作身份不在编译产物里：由宿主按事实表的语义特征解析。</summary>
public enum CompiledStepRole : byte
{
    /// <summary>第一条 DoT。</summary>
    DotFirst = 0,

    /// <summary>第二条 DoT，与第一条相隔一个 GCD。</summary>
    DotSecond = 1,

    /// <summary>合并刷新两条 DoT，让相位归零。</summary>
    DotRefresh = 2,

    /// <summary>本轮第一首歌，须早于第一件团辅。</summary>
    Song = 3,

    /// <summary>团辅开关。</summary>
    PartyBuff = 4,

    /// <summary>稳态填充 GCD。</summary>
    Filler = 5,
}

/// <summary>相位绑定的一步：落在哪个时刻、承担哪个语义角色、走哪条车道。</summary>
public readonly record struct CompiledQuotaStep(long AtMs, CompiledStepRole Role, ResolverLane Lane);

/// <summary>
/// 把玩家意图（双团辅落在第几个 GCD）与周期配额编译成一份相位绑定的形状。
/// 只有一层相位排布，不是逐步比较，也不查动作目录：产物只带语义角色。
/// </summary>
public sealed class QuotaShapeCompiler
{
    private readonly byte _targetBurstGcd;
    private readonly long _periodMs;
    private readonly long _gcdMs;
    private readonly long _dotDurationMs;
    private readonly long _weaveMs;

    /// <summary>建立编译器。所有机制时长由调用方从职业事实传入，本类型不读事实表。</summary>
    public QuotaShapeCompiler(byte targetBurstGcd, long periodMs, long gcdMs, long dotDurationMs, long weaveMs)
    {
        _targetBurstGcd = targetBurstGcd;
        _periodMs = periodMs;
        _gcdMs = gcdMs;
        _dotDurationMs = dotDurationMs;
        _weaveMs = weaveMs;
    }

    /// <summary>编译一次得到按时刻升序的形状。空意图或非法步长返回空形状。</summary>
    public CompiledQuotaStep[] Compile(CompiledQuota quota)
    {
        if (_targetBurstGcd == 0 || _gcdMs <= 0 || _periodMs <= 0 || _dotDurationMs <= 0)
            return [];

        var steps = new List<CompiledQuotaStep>();
        var burstAt = (long)(_targetBurstGcd - 1) * _gcdMs;

        // 歌排在周期起点：它必须早于第一件团辅，且是资源循环的第一环。
        steps.Add(new(0, CompiledStepRole.Song, ResolverLane.Ogcd));

        // 两条 DoT 相邻一拍：相位差恰为一个 GCD，之后由合并刷新维持。
        steps.Add(new(0, CompiledStepRole.DotFirst, ResolverLane.Gcd));
        steps.Add(new(_gcdMs, CompiledStepRole.DotSecond, ResolverLane.Gcd));

        // 玩家意图：双团辅落点。同一拍内按织入间隔排开三件开关。
        for (var index = 0; index < 3; index++)
            steps.Add(new(burstAt + index * _weaveMs, CompiledStepRole.PartyBuff, ResolverLane.Ogcd));

        // 守恒：在第一条 DoT 到期前合并刷新，第一个周期内必然出现一发。
        steps.Add(new(_dotDurationMs - _gcdMs, CompiledStepRole.DotRefresh, ResolverLane.Gcd));

        // 配额绑定：每个绑定按配额量在该相位之后补填充 GCD。
        if (!quota.IsEmpty)
        {
            foreach (var binding in quota.Bindings)
            {
                if (binding.Amount <= 0 || binding.PhaseMs < 0)
                    continue;
                for (var unit = 0; unit < binding.Amount; unit++)
                {
                    var at = binding.PhaseMs + unit * _gcdMs;
                    if (at < _periodMs)
                        steps.Add(new(at, CompiledStepRole.Filler, ResolverLane.Gcd));
                }
            }
        }

        // 稳态：其余 GCD 槽用填充补齐，跳过已被结构步骤占住的槽。
        var occupied = new HashSet<long>();
        foreach (var step in steps)
            if (step.Lane == ResolverLane.Gcd)
                occupied.Add(step.AtMs / _gcdMs);

        for (var slot = 0L; slot * _gcdMs < _periodMs; slot++)
        {
            if (occupied.Contains(slot))
                continue;
            steps.Add(new(slot * _gcdMs, CompiledStepRole.Filler, ResolverLane.Gcd));
        }

        return [.. steps.OrderBy(step => step.AtMs)];
    }
}
