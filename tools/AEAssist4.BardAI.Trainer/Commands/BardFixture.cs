using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// **固定局面夹具**：`eval reconcile` 与 `eval siblings` 共用的那个"有内容的起点"。
///
/// <para>
/// 抽成一个类型不是为了复用几行代码，而是为了让两个命令**量的是同一个局面**。
/// 两个文件各写一份夹具，第一次改机制（比如给歌补一条状态）就会漂开，
/// 而漂开之后"reconcile 说 A、siblings 说 B"没有任何断言能发现——
/// 它们看起来只是两个不同命令的读数。
/// </para>
/// <para>
/// 夹具分两档：冷起点（只有目标，什么 buff 都没有）与交战局面（唱歌、上 DoT、推过三跳）。
/// 冷起点上闭式估值必然为 0，这不是坏档；只跑冷起点才会把它读成缺陷。
/// </para>
/// </summary>
internal static class BardFixture
{
    /// <summary>夹具目标的对象 id。</summary>
    internal const int TargetObjectId = 7;

    /// <summary>`mages-ballad` 的动作 id。</summary>
    internal const int MagesBallad = 114;

    /// <summary>`caustic-bite` 的动作 id。</summary>
    internal const int CausticBite = 7_406;

    /// <summary>`caustic-bite` 施加在目标身上的那条 DoT 状态 id（见 facts.json）。</summary>
    internal const uint CausticBiteStatus = 1_200;

    /// <summary>交战局面推到哪一刻：9 秒（跨过三个 DoT 跳点）。</summary>
    internal const long EngagedAdvanceMs = 9_000;

    /// <summary>建内核。视界是**构造期**的那个，决定 `CombatEndMs`。</summary>
    internal static BardPlanningKernel CreateKernel(long horizonMs) => new(horizonMs);

    /// <summary>冷起点：内核起点 + 一个目标。</summary>
    internal static PlannerState CreateStart(BardPlanningKernel kernel)
    {
        var start = kernel.CreateStart();
        BardPlanningKernel.AddTarget(ref start, PlanTargetId.For(TargetObjectId, 1));
        return start;
    }

    /// <summary>
    /// 把交战局面再往前推到 <paramref name="atMs"/>，用来看"DoT 快到期"这类局面的读数。
    ///
    /// <para>
    /// 存在的理由是 P2.3 的结论：冷起点与刚唱完歌这两个局面上，改一个搜索切法造成的
    /// 抖动（噪声）是"第一名领先第二名"（信号）的 5–8 倍，于是它们证不了模型对错。
    /// 而"DoT 还剩几秒到期时刷不刷"这种局面的真实差额是一整条 DoT，
    /// 量级上本来就该压过抖动——用它才可能得到噪声 &lt; 信号的读数。
    /// </para>
    /// </summary>
    internal static bool AdvanceTo(BardPlanningKernel kernel, ref PlannerState state, long atMs, out string reason)
    {
        var advanced = kernel.AdvanceTo(state, atMs, PlanRandomOutcome.None, events: null);
        if (!advanced.IsValid)
        {
            reason = $"the kernel could not reach {atMs}ms";
            return false;
        }

        state = advanced.NextState;
        reason = string.Empty;
        return true;
    }

    /// <summary>
    /// 把冷起点推成交战局面：唱歌、给目标上 DoT、推过三跳。
    ///
    /// <para>
    /// **只走内核自己的接口**（<see cref="IPlanningKernel.Apply"/> /
    /// <see cref="IPlanningKernel.AdvanceTo"/>），不直接改状态字段：
    /// 手改状态会让这个夹具绕过机制层，于是它量到的东西与生产路径无关。
    /// </para>
    /// </summary>
    internal static bool Engage(BardPlanningKernel kernel, ref PlannerState state, out string reason)
    {
        var song = PlanAction.Of(MagesBallad, PlanActionKind.Ogcd, PlanTarget.Self);
        if (!kernel.Apply(state, song, out var afterSong, out _))
        {
            reason = "the kernel rejected the song";
            return false;
        }

        state = afterSong;
        var dot = PlanAction.Of(CausticBite, PlanActionKind.Gcd, PlanTarget.EnemyOf(TargetObjectId, 1));
        if (!kernel.Apply(state, dot, out var afterDot, out _))
        {
            reason = "the kernel rejected the DoT";
            return false;
        }

        state = afterDot;

        // 推到**固定**的一刻，而不是"推三次下一个事件"。
        //
        // `AdvanceToNextEvent` 的粒度由事件决定（下一跳 DoT、复唱转好、歌到点），
        // 三次可能只走 7.5 秒、也可能一步就跨过歌的 45 秒到期——后一种会把刚上的 DoT
        // 一起送走，夹具于是变成另一种局面，读数也就失去了可比性。
        // `AdvanceTo` 是"时间推进的唯一入口"，钉死终点后这个夹具才是可复现的。
        var advanced = kernel.AdvanceTo(state, EngagedAdvanceMs, PlanRandomOutcome.None, events: null);
        if (!advanced.IsValid)
        {
            reason = "the kernel could not advance to the engaged instant";
            return false;
        }

        state = advanced.NextState;

        // 守住这个夹具的**前提**：9 秒时歌还在唱、DoT 还在跳。前提不成立说明机制变了，
        // 这时候读数没有意义，直接报出来比悄悄跑下去好。
        if (BardMechanics.SongOf(in state) == 0)
        {
            reason = "the song is gone before the engaged instant";
            return false;
        }

        // DoT 挂**在敌人身上**（7406 是动作 id；它施加的状态是 1200），不是自身状态。
        // 第一版这里查了 `IndexOfSelfStatus(CausticBite)`，恒为 -1，夹具因此一步都跑不过去。
        if (!HasEnemyDot(in state, CausticBiteStatus))
        {
            reason = "the DoT is gone before the engaged instant";
            return false;
        }

        reason = string.Empty;
        return true;
    }

    /// <summary>
    /// 目标身上是否还有那条 DoT。DoT 状态挂在敌人槽位上（<see cref="PlanEnemySlot.Statuses"/>），
    /// 与自身状态表是两张表——查错表只会得到恒假的答案。
    /// </summary>
    internal static bool HasEnemyDot(in PlannerState state, uint statusId)
    {
        var slot = state.IndexOfEnemy(PlanTargetId.For(TargetObjectId, 1));
        if (slot < 0)
            return false;

        var statuses = state.Enemies[slot].Statuses;
        for (var index = 0; index < PlanCapacity.EnemyStatusesPerEnemy; index++)
        {
            if (statuses[index].StatusId == statusId && statuses[index].IsActiveAt(state.NowMs))
                return true;
        }

        return false;
    }

    /// <summary>
    /// 动作 id → 目录键。用的是**机制侧动作表**的键，不是包的动作目录：
    /// 这份读数要能对着 facts.json 一起看，而包目录里有几发是包的别名。
    /// </summary>
    internal static string KeyOf(int actionId)
    {
        if (actionId == 0)
            return "wait";

        foreach (var spec in BardActionTable.Actions)
        {
            if (spec.ActionId == actionId)
                return spec.Key;
        }

        return $"#{actionId}";
    }
}
