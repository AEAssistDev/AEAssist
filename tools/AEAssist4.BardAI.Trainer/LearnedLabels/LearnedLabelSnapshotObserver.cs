using AEAssist4.BardAI.Trainer.Learned;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 只读观察钩子：在切点行 <see cref="IReplayRowObserver.BeforeRow"/> 时读出决策快照（时刻与动作 id 都匹配才读）。
/// 切点行是截断前缀的最后一行，所以最后一次匹配即切点。
/// </summary>
internal sealed class LearnedLabelSnapshotObserver : IReplayRowObserver
{
    private readonly LearnedLabelCut _cut;
    private readonly LearnedLabelCutContext _context;

    /// <summary>切点处读出的快照；未到达切点时为 null。</summary>
    public LearnedDecisionSnapshot? Snapshot { get; private set; }

    /// <summary>构造：绑定切点与切点上下文。</summary>
    public LearnedLabelSnapshotObserver(LearnedLabelCut cut, LearnedLabelCutContext context)
    {
        _cut = cut;
        _context = context;
    }

    /// <summary>行前回调：仅当行是切点行时读世界。</summary>
    public void BeforeRow(SimulatedCombatWorld world, FflogsReferenceSequence.ActionRow row)
    {
        if (row.T == _cut.TimeMs && row.Id == _cut.ActionId)
            Snapshot = LearnedLabelSnapshotReader.Read(world, _cut.TimeMs, _context);
    }
}
