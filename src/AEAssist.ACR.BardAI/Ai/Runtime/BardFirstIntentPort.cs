using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// **方案的首动作在这里变成一条可拒的意图**——BardPlannerBridge 里"读方案、判合法性、
/// 签 token"的那一段。
///
/// <para>
/// 它是 owner 语义的唯一出口（计划 §5.2 ①）：动作、目标、lane 全部来自缓存里那条已采用的方案，
/// 不是任何一条 lane 自己的求值。搬出来之后，"方案怎么说"与"方案怎么算出来"分居两个文件，
/// 于是"签错了"与"算错了"在 diff 上不再长得一样。
/// </para>
/// <para>
/// <b>它不写方案、不跑搜索、不改状态。</b> 唯一写操作是 <see cref="ConsumeFirstIntent"/> 推进
/// 缓存游标——那是"这一步已经交出去了"的记账，不是决策。
/// </para>
/// </summary>
public sealed class BardFirstIntentPort
{
    private readonly BardPlanningKernel _kernel;
    private readonly PlanReplanCache _cache;

    // 投影状态的读取口。**不缓存快照**：它必须是"这一刻的投影"，缓存一份就会让
    // IsLegal 判在上一帧的世界里。
    private readonly Func<PlannerState> _projected;

    /// <summary>构造一个端口；三个依赖都由 <see cref="BardPlannerBridge"/> 持有。</summary>
    public BardFirstIntentPort(BardPlanningKernel kernel, PlanReplanCache cache, Func<PlannerState> projected)
    {
        _kernel = kernel;
        _cache = cache;
        _projected = projected;
    }

    private PlannerState Projected => _projected();

    /// <summary>
    /// 把当帧**方案**里的首个动作读成一张首动作 token（计划 §5.2 ①）。
    ///
    /// <para>
    /// 它是那条"唯一链"今天在 `src/` 里唯一真实存在的方案源：token 里的动作、目标与 lane
    /// 全部来自 <see cref="PlanReplanCache"/> 里那条已采用的方案，而不是任何一条 lane 自己的求值。
    /// </para>
    /// <para>
    /// <b>为什么还要判合法性。</b> 方案是上一帧（或更早）产出的；期间目标可能死了、资源可能被
    /// 别的东西花掉、连击可能断了。把这些读数原样当"现在该做的事"，等于把过期方案当成实时意图。
    /// 不合法就不签 token —— 两条 lane 回到各自的判据，那也是改动前的行为。
    /// </para>
    /// <para>
    /// <b>为什么有效期只有一格 GCD。</b> 没有上界时，一个宿主永远拒绝的 oGCD 会让 GCD lane
    /// 永远让路（死锁）；有上界最多让掉一格，之后重新判。这一点与"不靠缓存了几毫秒猜有效"不冲突：
    /// 上界是**协议的一部分**（一次让路的范围），不是一个陈旧度猜测。
    /// </para>
    /// <para>
    /// 返回 <c>false</c>（含"缓存里没有方案"、"方案已越视界"、"首动作不是 lane 动作"）时
    /// <paramref name="token"/> 是 <see cref="PlanFirstIntentToken.None"/>。
    /// </para>
    /// <para>
    /// **返回 <c>false</c> 有两种意思，而调用方拿不到区分**：一种是"没有可用的方案"
    /// （缓存空 / 已越视界 / 首步不属于任何 lane），另一种是"方案说了话，而它说的是等"
    /// （首步是未来推进、首步是一等 `Wait`、或首步动作此刻不合法）。
    /// </para>
    /// <para>
    /// <b>我试过把两者用一个"方案有意见"的标志分开，撤回了。</b> 理由是那些"方案在说等"
    /// 的帧里，lane 用搜索把动作**提前一拍排进宿主队列**是这条 lane 本来的职责：
    /// 实测把它们堵成 `NoDecision` 之后，单场 GCD 从 49 发掉到 38 发、出现 2 次整格空转
    /// （`CombatRunCheck` 报"有 2 次整整一格 GCD 白白过去"）。判据因此留在
    /// "方案覆盖了多少个 GCD 机会"（`PlannerCoverageTests`），而不是"搜索一次都没被问过"。
    /// </para>
    /// </summary>
    /// <param name="nowMs">当帧时刻。</param>
    /// <param name="planVersion">当前计划版本（由持有者维护；token 原样带上它）。</param>
    /// <param name="token">签出的 token。</param>
    public bool TryReadFirstIntent(long nowMs, long planVersion, out PlanFirstIntentToken token)
    {
        var reading = ReadFirstIntent(nowMs, planVersion, default);
        token = reading.Token;
        return reading.HasAction;
    }

    /// <summary>
    /// **owner 这一帧的意见**：动作、等待（带原因与下一次复查时刻）、或"没有方案"。
    ///
    /// <para>
    /// 这是计划 §5 固定语义的落点。旧入口 <see cref="TryReadFirstIntent"/> 只回答"有没有动作"，
    /// 于是"方案说等"与"没有方案"在两条 lane 眼里是同一个 <c>false</c>，它们只能各自去问
    /// 束搜索——那正是"等着的格被顺手交了一发"（§31 记录的整格空转就是这么来的）。
    /// </para>
    /// <para>
    /// <b><paramref name="window"/> 参与判据，这是本轮的第二处架构改动。</b>
    /// 真实宿主的 GCD 队列窗口是 500 ms：一发 GCD 在 `GcdRemainingMs <= 500` 时就能提交，
    /// 却落在下一个 GCD 边界上。旧实现把"能交的时刻"直接当成"现在"，于是"提前一拍排队"
    /// 这件事只能由 lane 侧的旧 `Select` 顺手做掉——而它顺手做掉的是**方案的时间结构**。
    /// 现在 owner 自己算两个时刻：<see cref="PlanFirstIntentToken.NotBeforeMs"/> 是**可提交**时刻，
    /// <see cref="PlanFirstIntentToken.EffectiveAtMs"/> 是**落地**时刻，两者相差一个队列窗口。
    /// </para>
    /// <para>
    /// 窗口还没开时返回 <see cref="PlanWaitCause.QueueWindowNotOpen"/>，`NextReviewMs` 就是那个
    /// 可提交时刻——于是"等"是可数的、有下界的，而不是每帧重新猜一次。
    /// </para>
    /// </summary>
    /// <param name="nowMs">当帧时刻。</param>
    /// <param name="planVersion">当前计划版本。</param>
    /// <param name="window">宿主本帧的执行窗口（决定"现在能不能交"）。</param>
    public PlanFirstIntentReading ReadFirstIntent(long nowMs, long planVersion, in ExecutionWindow window)
    {
        // **越过视界就不签。**
        //
        // 这一条不能只靠 `IsLegal`：动作本身往往仍然合法（GCD 转好了、资源还在），
        // 于是"方案早就不覆盖这一刻了"这件事在合法性上**完全看不出来**。
        // 症状是首动作被无限期重签，GCD lane 一直让路给一条两秒前的方案——
        // 与"不跨帧沿用"是同一个失效方向，只是入口在视界而不是版本。
        if (_cache.Entry is not { } entry)
            return PlanFirstIntentReading.None(nowMs);

        if (PlannerClock.IsKnown(entry.HorizonMs) && nowMs >= entry.HorizonMs)
            return PlanFirstIntentReading.None(nowMs);

        // 对齐到当帧：游标之前的推进步已经落在过去，它们描述的是历史，不是"现在该做什么"。
        if (entry.AlignTo(nowMs) is not { } aligned)
            return PlanFirstIntentReading.None(nowMs);

        // **首步是什么就是什么，不穿过推进步去找动作。**
        //
        // 这里原来写的是 `if (step.IsAdvance) continue;` —— 循环越过推进步，把后面的动作
        // 提前签出来。那等于把方案里的"等"擦掉：方案说"先等到 5 900，再打这一发"，
        // 桥却在本帧就签了那一发，于是"等待"这一段在两条 lane 眼里根本不存在，
        // 方案的时间结构只剩动作序列。计划 §3.1 ③ 的原话是"首步是未来推进，输出等待，
        // 不穿过推进找动作"，`continue` 正是它禁止的那个形状。
        //
        // `AlignTo` 已经跳过所有**落在过去**的推进步，所以走到这里的推进步一定在未来：
        // 在它到期之前，方案说的事还没轮到，这一帧就是不签（lane 回到各自的判据，等于等待）。
        var step = aligned.Steps[aligned.StepIndex];
        if (step.IsAdvance)
        {
            // **方案在说等，而且现在说得出来了。**
            //
            // 以前这一支返回 `false`——于是"方案说等到 5 900" 与"根本没有方案"在 lane 眼里
            // 是同一件事，两条 lane 只能各自去问束搜索。§31 记录过那次尝试：加了标志位之后
            // 整格 GCD 空转 2 次、GCD 从 49 掉到 38。**那次失败的原因不是"分开"错了，而是
            // 分开之后没有任何人接手"提前一拍排队"**——旧 `Select` 被堵死，队列就没人排了。
            //
            // 现在的形状不同：等待本身带 `NextReviewMs`（= 方案说的那一刻），而
            // **队列窗口内的排行动作由 `Action` 档自己承担**（见下面 `NotBeforeMs` 那一段）。
            // 也就是说这套协议把"§31 里旧 `Select` 顺手做掉的那件事"接了过来，
            // 而不是把它禁掉。
            return PlanFirstIntentReading.Wait(PlanWaitCause.PlanWaitStep, step.AdvancedToMs);
        }

        var action = step.Action;
        if (!action.HasAction)
        {
            // 一等 `Wait` 动作：方案判断此刻不该出手，`WaitUntilMs` 就是下一次复查时刻。
            return PlanFirstIntentReading.Wait(PlanWaitCause.PlanWaitStep, action.WaitUntilMs);
        }

        PlanIntentLane lane;
        switch (action.Kind)
        {
            case PlanActionKind.Gcd:
                lane = PlanIntentLane.Gcd;
                break;
            case PlanActionKind.Ogcd:
                lane = PlanIntentLane.Ogcd;
                break;
            // 物品/药水/等待都不是两条 lane 职责内的动作：没有归属就报 `NoLane`，
            // 而不是硬塞进某一条 lane（那会让那条 lane 去交一个它不会交的动作）。
            default:
                return PlanFirstIntentReading.Wait(PlanWaitCause.NoLane, nowMs);
        }

        // **这里**不判"宿主这一帧还有没有编织插槽"。
        //
        // 我一度在这里加过一道 `!window.OgcdQueueOpen && window.WeavesThatFit <= 0` 的门，
        // 理由是"方案说有 oGCD、宿主发不出去，那一格就白空了"。**那道门是错的，已删**：
        // 让路本来就已经消费了同一条宿主事实——`PlanFirstIntentGate.MustYield` 的
        // `otherLaneCanSubmit` 参数传的就是 `frame.ExecutionWindow.CanSubmitOgcd`。
        // 在签发处再判一次，等于给同一件事造第二个真相源，而两者对"报了窗口但没有插槽"
        // 与"整份窗口都没报"这两种情形的判断并不一致：夹具里 `GcdRemainingMs = 0`
        // （GCD 已就绪、这一帧一个编织都塞不下）会被这道门读成"不许签"，
        // 于是**首动作是 oGCD 的方案在测试夹具里根本签不出来**——`PlanFirstIntentTests`
        // 里钉着 token 形状的那几条因此整片变红，而它们与这条门想防的症状毫无关系。
        //
        // 结论：签发只回答"方案说了什么、这一发此刻合不合法"；"这一帧能不能交出去"
        // 归宿主窗口与 `ExecutionWindowGates`，"要不要让路"归 `MustYield`。三者各管一段。

        // **"包不认识这个动作"与"这一发该等"在这里合成为 `Illegal`，由 lane 再拆一次。**
        //
        // 桥分不开这两件事（`IsLegal` 对两者都只说"不合法"），而 lane 分得开：它要按机制 id
        // 反查 catalog（`BardActions.TryFindByCanonicalId`）、要按 lane 判动作族、要判目标还在不在。
        // 所以拆分的责任放在 lane（`BardResolver.TryResolveFirstIntent` 的五个理由），
        // 桥只诚实报"方案点名了这一发，但此刻进不去"。**旧实现连这一档都没有**：
        // 它返回 `false`，于是"方案说不合法"与"没有方案"完全同形。
        if (!_kernel.IsLegal(Projected, action, out _))
            return PlanFirstIntentReading.Wait(PlanWaitCause.Illegal, nowMs);

        // **两个时刻，必须分开**（计划 §5.1）。
        //
        //   ① `NotBeforeMs`   = 可以向宿主提交的最早时刻（窗口里就能交）
        //   ② `EffectiveAtMs` = 这一发生效的时刻（GCD 周期边界）
        //
        // 真实宿主的窗口是 500 ms：`CanSubmitGcd` 在 `GcdRemainingMs <= 500` 时为真，
        // 也就是说提交时刻可以比生效时刻**早整整一个窗口**。旧实现把 `NotBeforeMs` 写成
        // `nowMs`、`ExpiresAtMs` 写成 `nowMs + GcdDurationMs`，于是"能交"与"生效"是同一个数——
        // 那一格提前排队的动作在读数里永远说自己"现在就生效了"。
        //
        // 现在：GCD 的可提交时刻 = 下一个 GCD 边界往前推一个队列窗口（宿主真的会收下的最早时刻），
        // 生效时刻 = 那个 GCD 边界。窗口还没开时返回等待，`NextReviewMs` 就是可提交时刻。
        var gcdDurationMs = Projected.GcdDurationMs;
        var effectiveAtMs = lane == PlanIntentLane.Gcd
            ? PlannerClock.IsKnown(Projected.NextGcdAtMs) && Projected.NextGcdAtMs > nowMs
                ? Projected.NextGcdAtMs
                : nowMs
            : nowMs;
        var queueWindowMs = window.GcdQueueOpenMs ?? 0;
        // **倒计时里的预拉**：宿主说"还有 N 毫秒开怪"时，这一发的生效时刻就在开怪之后，
        // 而"现在"还没进战斗。不让它提前交出去，预铺 DoT 就永远落在开怪之后，等于放弃了一整格。
        //
        // 只放宽 `NotBeforeMs`（可提交时刻），`EffectiveAtMs` 仍是真实生效时刻：
        // 动作在倒计时里被排进队列，真正落地要等 GCD 转好——计划 §5 要求"可排队"与
        // "已生效"分开，这两个字段就是那条线。是否真的是预拉动作由 lane 标记
        // （`ActionIntent.PrePull`），宿主只认那个标记，所以这里放宽不会被当成"随便出手"。
        if (window.PrePullOpenMs is not null)
        {
            var prePullToken = new PlanFirstIntentToken(
                action.ActionId,
                lane,
                nowMs,
                nowMs + gcdDurationMs,
                action.Target.Enemy,
                planVersion,
                nowMs)
            {
                EffectiveAtMs = effectiveAtMs,
                IsPrePull = true
            };
            return PlanFirstIntentReading.Action(in prePullToken, nowMs);
        }
        var notBeforeMs = lane == PlanIntentLane.Gcd
            ? Math.Max(nowMs, effectiveAtMs - queueWindowMs)
            : nowMs;

        // 窗口还没开：不是"没方案"，也不是"这一发不合法"，是**还不到交的时刻**。
        // 这一档必须能数出来——它就是"提前一拍排队"的全部工作量所在。
        if (notBeforeMs > nowMs)
            return PlanFirstIntentReading.Wait(PlanWaitCause.QueueWindowNotOpen, notBeforeMs);

        var token = new PlanFirstIntentToken(
            action.ActionId,
            lane,
            notBeforeMs,
            nowMs + gcdDurationMs,
            action.Target.Enemy,
            planVersion,
            nowMs)
        {
            EffectiveAtMs = effectiveAtMs
        };
        return PlanFirstIntentReading.Action(in token, nowMs);
    }

    /// <summary>
    /// **记下"首动作已经交出去了"**，于是下一帧不再从同一格重签。
    ///
    /// <para>
    /// 首动作 token 回答的是"这一帧该由哪条 lane 交出哪一个动作"。它说"哪一个"就隐含
    /// "交出去之后这一步就过去了"——否则同一条方案会在它的**整个视界**里每帧重签同一发。
    /// 视界通常是两秒（三到四发 GCD），症状是"方案说先补伶仃、结果连补三次"。
    /// </para>
    /// <para>
    /// 今天这条路径只在 <c>Own</c> 分支命中时被调用（<see cref="BardResolver"/>）。**没有它
    /// 也能跑**，因为视界到点会整体换方案；那正是这个缺陷此前没被发现的原因——它被
    /// "视界很短"掩盖着，一旦有人把视界放长（或者方案里有多步）就立刻露出。
    /// </para>
    /// <para>
    /// 只推进一格而不是清空：方案里剩下的步仍然要按顺序交出去。推进到末尾之后
    /// <see cref="PlanCacheEntry.AlignTo"/> 会返回 null，取首动作自然变成"没有"。
    /// </para>
    /// </summary>
    public void ConsumeFirstIntent()
    {
        if (_cache.Entry is not { } entry)
            return;

        _cache.Store(entry.AdvanceCursor());
    }
}


