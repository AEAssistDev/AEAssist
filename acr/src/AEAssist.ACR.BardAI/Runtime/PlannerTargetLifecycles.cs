using AEAssist4.CombatRoutine.Ai.Planning;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// **把帧上看到的 <c>ObjectId</c> 折成规划器要的生命周期身份**（<see cref="PlanTargetId"/>）。
///
/// <para>
/// 契约要求"同一 <c>ObjectId</c> 被复用给重生后的敌人时，旧 DoT 快照与旧义务必须一起作废"。
/// 规划器因此不用裸 <c>ObjectId</c> 当身份，而是给每个目标发一个生命周期序号。
/// </para>
/// <para>
/// <b>序号从哪里来。</b> 帧数据里没有"这个实体是第几次出现"这样的字段，所以只能在包内按
/// **出现/消失的边沿**发号：一个 <c>ObjectId</c> 这一帧出现、下一帧消失、再下一帧又出现，
/// 就当作重生，序号 +1。同一次连续出现期间序号不变——**不能每帧 +1**，那会让身份每帧都变，
/// 旧快照永远作废、缓存永不命中。
/// </para>
/// <para>
/// <b>它是有意的保守估计。</b> 目标切走一帧再切回来（比如玩家手选目标）也会被当成重生，
/// 代价是旧快照被丢弃一次；反方向（把重生当成同一个身体）会让新身体继承旧 DoT 快照与义务，
/// 那是契约明令禁止的。两个方向的代价不对称，所以取保守方向。
/// </para>
/// <para>
/// 容量固定为 <see cref="PlanCapacity.Enemies"/>：超过时抛出，由调用方在**放槽位之前**
/// 用 <c>state.EnemyCount</c> 检查并计数——这里不静默丢，也不覆盖一个本帧还要用的身份。
/// </para>
/// </summary>
internal sealed class PlannerTargetLifecycles
{
    private readonly ulong[] _objectIds = new ulong[PlanCapacity.Enemies];
    private readonly int[] _ordinals = new int[PlanCapacity.Enemies];
    private readonly bool[] _seenThisFrame = new bool[PlanCapacity.Enemies];
    private readonly bool[] _used = new bool[PlanCapacity.Enemies];

    // 单调递增，永不回绕到 <= 0；`PlanTargetId.For` 要求序号从 1 开始。
    private int _nextOrdinal = 1;

    /// <summary>开始一帧：清掉"本帧见过"的标记。</summary>
    public void BeginFrame() => Array.Clear(_seenThisFrame);

    /// <summary>
    /// 取得这个 <c>ObjectId</c> 本帧的生命周期身份；<paramref name="objectId"/> 为 0 时返回
    /// <see cref="PlanTargetId.None"/>（调用方不该拿它当目标，但这里不抛）。
    ///
    /// <para>同一帧内重复调用同一个 id 返回同一个身份（幂等），不去重是调用方的事。</para>
    /// </summary>
    public PlanTargetId Observe(ulong objectId)
    {
        if (objectId == 0)
            return PlanTargetId.None;

        for (var index = 0; index < PlanCapacity.Enemies; index++)
        {
            if (!_used[index] || _objectIds[index] != objectId)
                continue;
            _seenThisFrame[index] = true;
            return new PlanTargetId(_ordinals[index], objectId);
        }

        var slot = FreeSlot();
        _used[slot] = true;
        _seenThisFrame[slot] = true;
        _objectIds[slot] = objectId;
        _ordinals[slot] = _nextOrdinal++;
        return new PlanTargetId(_ordinals[slot], objectId);
    }

    /// <summary>
    /// 结束一帧：本帧没再见到的条目作废，于是它下次出现时会被当成重生。
    ///
    /// <para>
    /// **必须每帧调用一次**。漏掉它，消失的目标会一直占着旧序号，
    /// "同一 ObjectId 重生"就退化成"同一个身体"——而那正是契约禁止的那一格，
    /// 且症状只是 DoT 快照没有被清掉，很难归因。
    /// </para>
    /// </summary>
    public void EndFrame()
    {
        for (var index = 0; index < PlanCapacity.Enemies; index++)
        {
            if (_used[index] && !_seenThisFrame[index])
                _used[index] = false;
        }
    }

    /// <summary>新一场（`OnEnter`/死亡恢复）：所有序号作废。</summary>
    public void Reset()
    {
        Array.Clear(_used);
        Array.Clear(_seenThisFrame);
        Array.Clear(_objectIds);
        Array.Clear(_ordinals);
        _nextOrdinal = 1;
    }

    // 空槽优先；没有空槽时复用"本帧还没见到"的第一个。
    // 两者都没有 ⇒ 本帧见到的不同 id 超过容量。**抛而不是覆盖**：覆盖会让一个本帧还要用的
    // 身份被悄悄换成另一个对象，而调用方完全看不出来。桥的调用点保证一帧最多三个目标，
    // 所以这一支结构上到不了；到得了就说明投影的来源数真的超了容量，应当在开发期炸掉。
    private int FreeSlot()
    {
        for (var index = 0; index < PlanCapacity.Enemies; index++)
        {
            if (!_used[index])
                return index;
        }

        for (var index = 0; index < PlanCapacity.Enemies; index++)
        {
            if (!_seenThisFrame[index])
                return index;
        }

        throw new InvalidOperationException(
            $"PlannerTargetLifecycles holds {PlanCapacity.Enemies} slots and this frame already observed "
            + "that many distinct object ids; refusing to overwrite a live identity.");
    }
}

