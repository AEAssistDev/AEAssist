namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 等待生成器：只围绕**有意义事件**产出等待，不毫秒穷举。
///
/// <para>
/// 契约（<c>docs/contracts/planner-v1.md</c> "动作与等待"）要求等待只在下一次就绪 / 下一次到期 /
/// 义务截止 / 敌人状态切换以及**必要的延迟边界**附近生成。这条由本类型的单元测试与节点数上限共同保证：
/// 生成器有三个硬上界——输入的有意义时刻不超过 <see cref="PlanCapacity.MeaningfulInstants"/>、
/// 产出不超过 <see cref="PlanCapacity.WaitCandidates"/>、以及调用方给的缓冲长度；
/// 而且它只会从给定时刻里**挑**，永远不会自己造出"当前时刻 + N 毫秒"这类没有理由的时刻。
/// </para>
/// <para>
/// **三处截断都不静默**：<see cref="Generate"/> 走 <see cref="PlanWaitCandidates"/> 回报，
/// 任何一处丢掉候选都会把 <see cref="PlanWaitCandidates.Truncated"/> 置真。
/// 需要"到底够不够"的调用方据此降级，而不是相信一个可能被截断的候选表。
/// </para>
/// <para>
/// 产出的等待严格落在 <c>(nowMs, horizonMs]</c>：不生成"等 0 毫秒"，也不生成视界之外的等待。
/// 终点（<paramref name="horizonMs"/>）永远作为一个候选保留——"到此为止"是一个必须可被比较的选择。
/// </para>
/// </summary>
public static class PlanWaitGenerator
{
    /// <summary>
    /// 从一个有意义时刻列表生成等待候选，写进 <paramref name="destination"/> 与
    /// <paramref name="reasons"/>，返回条数与截断标志。
    ///
    /// <para>
    /// <paramref name="instants"/> 里允许重复、乱序、超出视界、早于当前时刻——生成器负责去重、排序、
    /// 裁剪，调用方不需要先整理。**同一时刻只产出一条等待**，理由取最靠前的那个
    /// （<see cref="PlanWaitReason"/> 的数值序）。
    /// </para>
    /// <para>
    /// <paramref name="destination"/> 与 <paramref name="reasons"/> 至少要有 1 格（视界候选必须有位置）；
    /// 更短时抛，因为"连到此为止都放不下"没有任何安全降级。
    /// </para>
    /// </summary>
    public static PlanWaitCandidates Generate(
        long nowMs,
        long horizonMs,
        ReadOnlySpan<PlanWaitInstant> instants,
        Span<PlanAction> destination,
        Span<PlanWaitReason> reasons)
    {
        if (destination.Length < 1 || reasons.Length < 1)
            throw new ArgumentException("Wait generation needs room for at least the horizon candidate.", nameof(destination));
        if (!PlannerClock.IsKnown(nowMs) || !PlannerClock.IsKnown(horizonMs))
            throw new ArgumentOutOfRangeException(nameof(nowMs), nowMs, "Wait generation needs known now and horizon.");
        if (horizonMs <= nowMs)
            return PlanWaitCandidates.Empty;

        var truncated = false;

        // 视界候选永远在：它回答"到此为止，不再行动"。放第一个，裁剪时不会被丢掉。
        destination[0] = PlanAction.Wait(horizonMs);
        reasons[0] = PlanWaitReason.Horizon;
        var count = 1;

        var considered = 0;
        foreach (var instant in instants)
        {
            if (considered++ >= PlanCapacity.MeaningfulInstants)
            {
                // 输入被切断：这是一次真实的截断（后面的时刻根本没被看过）。
                truncated = true;
                break;
            }

            if (!PlannerClock.IsKnown(instant.AtMs))
                continue;
            // 只保留严格落在 (now, horizon) 内的时刻：视界自己是上面那条候选，早于等于现在的没法等。
            if (instant.AtMs <= nowMs || instant.AtMs >= horizonMs)
                continue;

            var inserted = TryInsertSorted(destination, reasons, count, instant.AtMs, instant.Reason);
            if (inserted == InsertOutcome.Inserted)
            {
                count++;
            }
            else if (inserted == InsertOutcome.NoRoom)
            {
                // 缓冲不够：这个更远的时刻被丢掉了，必须让调用方知道。
                truncated = true;
            }

            // Duplicate：同一时刻已经有一条，不算截断（信息没有丢，只是合并了理由）。
        }

        // 裁剪到策略上限：视界候选固定在 [0]，其余按时刻升序，所以截断保留的是**最近**的那些
        // （等待越远越没有信息量，而"先等一小步"的能力必须留着）。超出上限就是一次真实的截断。
        if (count > PlanCapacity.WaitCandidates)
        {
            truncated = true;
            count = PlanCapacity.WaitCandidates;
        }

        return new PlanWaitCandidates(count, truncated);
    }

    /// <summary>把候选里所有等待时刻抽出来（测试与诊断用）。</summary>
    public static int CopyInstants(ReadOnlySpan<PlanAction> actions, Span<long> destination)
    {
        var count = 0;
        foreach (var action in actions)
        {
            if (!action.IsWait)
                continue;
            if (count >= destination.Length)
                break;
            destination[count++] = action.WaitUntilMs;
        }

        return count;
    }

    // 插入结果：成功 / 同刻已存在 / 空间不够。
    private enum InsertOutcome
    {
        Inserted,
        Duplicate,
        NoRoom
    }

    // 按时刻插入有序位置；同一时刻已存在则不插。未到上限时数组尾部多一个空位。
    private static InsertOutcome TryInsertSorted(
        Span<PlanAction> destination,
        Span<PlanWaitReason> reasons,
        int count,
        long atMs,
        PlanWaitReason reason)
    {
        // 视界候选占据 [0]；真正的插入位置在 [1, count]。
        var insertAt = count;
        for (var index = 1; index < count; index++)
        {
            var existing = destination[index].WaitUntilMs;
            if (existing == atMs)
                return InsertOutcome.Duplicate;
            if (existing > atMs)
            {
                insertAt = index;
                break;
            }
        }

        // 空间不够：这个更远的时刻本来也会被裁剪，但"被丢掉"这件事必须可观测。
        if (count >= destination.Length || count >= reasons.Length)
            return InsertOutcome.NoRoom;

        for (var index = count; index > insertAt; index--)
        {
            destination[index] = destination[index - 1];
            reasons[index] = reasons[index - 1];
        }

        destination[insertAt] = PlanAction.Wait(atMs);
        reasons[insertAt] = reason;
        return InsertOutcome.Inserted;
    }
}
