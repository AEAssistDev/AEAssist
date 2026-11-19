using AEAssist4.JobPack;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Scenario;

/// <summary>每帧采样世界的成功提交，统计 GCD 与其它提交次数；两层闭环没有场景禁用判据，违规恒为 0。</summary>
internal sealed class SubmissionViolationMonitor
{
    private readonly SimulatedCombatWorld _world;
    private int _seenRequests;

    /// <summary>构造：world 为被采样世界。</summary>
    public SubmissionViolationMonitor(SimulatedCombatWorld world) =>
        _world = world ?? throw new ArgumentNullException(nameof(world));

    /// <summary>GCD 提交次数。</summary>
    public int Gcd { get; private set; }

    /// <summary>非 GCD 提交次数。</summary>
    public int Ogcd { get; private set; }

    /// <summary>违规提交次数：两层闭环无禁用判据，恒为 0，供结构门禁对账。</summary>
    public int Violations => 0;

    /// <summary>采样一次：若自上次以来有新的成功提交，按 lane 归类。</summary>
    public void Observe()
    {
        var requests = _world.ActionRequests;
        if (requests == _seenRequests)
            return;
        _seenRequests = requests;
        var actionId = _world.LastSuccessfulActionId;
        if (_world.IsDeclared(actionId, out var kind) && kind == SimulatedActionKind.Gcd)
            Gcd++;
        else
            Ogcd++;
    }
}
