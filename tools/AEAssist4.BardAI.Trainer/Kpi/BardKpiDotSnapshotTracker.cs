using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 采样器自己的两条 DoT 快照追踪：每帧看目标身上 DoT 的剩余，**剩余升到满档那一帧**（施加/刷新）把当时的
/// 增伤倍率（<see cref="BardDamageModel.CurrentMultiplier"/>）记成新快照。策略自己那份只在 lane 刷新时
/// 才更新（最多晚一两秒，还可能记到更晚一帧的倍率），不能拿来当采样口径。定长、每帧零分配。
/// </summary>
public sealed class BardKpiDotSnapshotTracker
{
    // DoT 在提交**之后**才落地，而帧在提交前已经采好；第一次在帧上看到它时剩余已是一步之后（实测 44_900）。
    // 所以"刚挂上"的判据要留一段余量：`>= 45_000` 永远不成立，会把每一次施加都漏掉。阈值与计算器共用一份。
    private const long FreshApplyThresholdMs = BardKpiDotConstants.FreshApplyThresholdMs;

    private long _causticRemainingMs = -1;
    private long _stormRemainingMs = -1;

    /// <summary>烈毒咬箭这一层快照的增伤倍率；还没见到施加时是 1.0（与观测层的默认一致）。</summary>
    public float CausticSnapshotMultiplier { get; private set; } = 1f;

    /// <summary>狂风蚀箭这一层快照的增伤倍率；还没见到施加时是 1.0。</summary>
    public float StormSnapshotMultiplier { get; private set; } = 1f;

    /// <summary>新一场开始：清掉上一场的剩余与快照（下一帧只有真的施加/刷新才会记倍率）。</summary>
    public void Reset()
    {
        _causticRemainingMs = -1;
        _stormRemainingMs = -1;
        CausticSnapshotMultiplier = 1f;
        StormSnapshotMultiplier = 1f;
    }

    /// <summary>
    /// 看一帧：两条 DoT 各自"剩余升到满档"时把当时的增伤倍率记成新快照。换目标时剩余也可能跳升，
    /// 但只有升到满档附近才说明这一层是刚被拍下的（DoT 跳伤只会让剩余降低）。
    /// </summary>
    public void Observe(in BardState state)
    {
        var caustic = state.CausticRemainingMs;
        if (caustic >= FreshApplyThresholdMs && caustic > _causticRemainingMs)
            CausticSnapshotMultiplier = BardDamageModel.CurrentMultiplier(in state);
        _causticRemainingMs = caustic;

        var storm = state.StormRemainingMs;
        if (storm >= FreshApplyThresholdMs && storm > _stormRemainingMs)
            StormSnapshotMultiplier = BardDamageModel.CurrentMultiplier(in state);
        _stormRemainingMs = storm;
    }
}

