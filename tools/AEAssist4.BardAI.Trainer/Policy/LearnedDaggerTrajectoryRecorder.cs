using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>
/// 探索轨迹记录：每帧检查世界的成功提交计数，新增提交则把 (时刻, 动作 id, GCD/oGCD, 目标) 记为一行合成 <see cref="FflogsReferenceSequence.ActionRow"/>。
/// 同一帧内若出现多次成功提交，只能读到最后一次的 id（世界只保留最近成功 id），其余计入 <see cref="MissedSubmissions"/>。
/// </summary>
public sealed class LearnedDaggerTrajectoryRecorder
{
    private readonly SimulatedCombatWorld _world;
    private readonly LearnedDaggerExploreHost _host;
    private int _seenRequests;

    /// <summary>构造：world 为被记录的世界，host 提供提交的目标标签。</summary>
    public LearnedDaggerTrajectoryRecorder(SimulatedCombatWorld world, LearnedDaggerExploreHost host)
    {
        _world = world ?? throw new ArgumentNullException(nameof(world));
        _host = host ?? throw new ArgumentNullException(nameof(host));
    }

    /// <summary>记录下来的合成行（按产生顺序，即时间升序）。</summary>
    public List<FflogsReferenceSequence.ActionRow> Rows { get; } = [];

    /// <summary>同帧多次成功提交中被丢失（无法单独记录）的次数。</summary>
    public int MissedSubmissions { get; private set; }

    /// <summary>采样一次：若自上次以来有新的成功提交，记录一行。</summary>
    public void Observe()
    {
        var requests = _world.ActionRequests;
        if (requests == _seenRequests)
            return;
        var delta = requests - _seenRequests;
        _seenRequests = requests;
        if (delta > 1)
            MissedSubmissions += delta - 1;

        var actionId = _world.LastSuccessfulActionId;
        var kind = _world.IsDeclared(actionId, out var declared) && declared == SimulatedActionKind.Gcd ? "gcd" : "ogcd";
        Rows.Add(new FflogsReferenceSequence.ActionRow
        {
            T = _world.MonotonicTimeMs,
            Id = actionId,
            Name = string.Empty,
            Kind = kind,
            Mapped = true,
            Target = _host.PendingTarget,
        });
    }
}
