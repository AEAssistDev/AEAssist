using AEAssist4.CombatRoutine.Ai.Planning;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>周期编译产物的一项：在哪个相位、保留哪一类资源、留多少。</summary>
public readonly record struct QuotaBinding(long PhaseMs, QuotaResource Resource, int Amount);

/// <summary>观察谓词：吃投影状态与当前相位，回答这一格是否应当解锁配额。</summary>
public delegate bool QuotaGate(in PlannerState state, long phaseMs);

/// <summary>周期编译产物：离线按闭合周期编译一次，在线执行只读这张表与谓词。</summary>
/// <para>引用类型且不是 <see cref="PlannerState"/> 的字段：状态面保持纯值，产物按场替换，不进相等性与缓存键。</para>
public sealed class CompiledQuota
{
    private readonly QuotaBinding[] _bindings;
    private readonly QuotaGate _gate;

    /// <summary>构造。绑定按相位升序保存，空表是合法的「本场没有配额」。</summary>
    public CompiledQuota(IReadOnlyList<QuotaBinding> bindings, QuotaGate gate)
    {
        ArgumentNullException.ThrowIfNull(bindings);
        ArgumentNullException.ThrowIfNull(gate);
        _bindings = new QuotaBinding[bindings.Count];
        for (var index = 0; index < bindings.Count; index++)
            _bindings[index] = bindings[index];
        Array.Sort(_bindings, static (left, right) => left.PhaseMs.CompareTo(right.PhaseMs));
        _gate = gate;
    }

    /// <summary>本场是否没有配额。空表时不改变任何决策。</summary>
    public bool IsEmpty => _bindings.Length == 0;

    /// <summary>编译产物里的绑定（只读）。</summary>
    public IReadOnlyList<QuotaBinding> Bindings => _bindings;

    /// <summary>查表 + 观察谓词：返回当前相位下、状态允许时仍应保留的资源类别（取相位不晚于它的最后一条正配额）。</summary>
    /// <para>谓词不成立或该相位没有绑定返回 null（不是某个默认资源），交给稳态策略。</para>
    public QuotaResource? ResourceAt(in PlannerState state, long phaseMs)
    {
        if (IsEmpty || !_gate(state, phaseMs))
            return null;

        QuotaBinding? active = null;
        foreach (var binding in _bindings)
        {
            if (binding.PhaseMs > phaseMs)
                break;
            if (binding.Amount <= 0)
                continue;
            active = binding;
        }

        return active?.Resource;
    }
}
