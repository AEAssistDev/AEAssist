using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// 每帧采样世界的成功提交（与 <see cref="BardEpisodeRunner"/> 的场景对账同口径）：统计 GCD / 其它提交次数，
/// 并把落在场景禁用判据内的提交记为违规。π₀ 的掩码已经排除禁用动作，所以正常情况下违规恒为 0；
/// 这里是独立的对账门，不是决策的一部分。
/// </summary>
internal sealed class Pi0ViolationMonitor
{
    private readonly SimulatedCombatWorld _world;
    private readonly Func<BardAction, bool>? _blocked;
    private int _seenRequests;

    /// <summary>构造：world 为被采样世界；blocked 为场景禁用判据（null = 无禁用）。</summary>
    public Pi0ViolationMonitor(SimulatedCombatWorld world, Func<BardAction, bool>? blocked)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _blocked = blocked;
    }

    /// <summary>GCD 提交次数。</summary>
    public int Gcd { get; private set; }

    /// <summary>非 GCD 提交次数（oGCD 等）。</summary>
    public int Ogcd { get; private set; }

    /// <summary>落在场景禁用判据内的提交次数。</summary>
    public int Violations { get; private set; }

    /// <summary>采样一次：若自上次以来有新的成功提交，逐条归类。</summary>
    public void Observe()
    {
        var requests = _world.ActionRequests;
        if (requests == _seenRequests)
            return;
        _seenRequests = requests;
        var actionId = _world.LastSuccessfulActionId;
        var known = _world.IsDeclared(actionId, out var kind);
        if (known && kind == SimulatedActionKind.Gcd)
            Gcd++;
        else
            Ogcd++;
        if (BardActions.TryFindByCanonicalId(actionId, out var action) && _blocked is not null && _blocked(action))
            Violations++;
    }
}

