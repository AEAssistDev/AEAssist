using System.Numerics;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
// Contracts 里也有一个同名枚举，这里要的是 MemApi 的那个（与 BardScenarioController 的别名口径一致）。
using ActionKind = AEAssist4.Framework.MemApi.ActionKind;

namespace AEAssist4.Simulation;

// 时基与推进：`SimulatedCombatWorld` 的这一部分。
public sealed partial class SimulatedCombatWorld
{
    // ── 时基 ────────────────────────────────────────────────────────

    /// <summary>模拟环境的唯一时基，供宿主替换掉 `IClock` 单例。</summary>
    public IClock Clock => _clock;

    public long MonotonicTimeMs => _clock.ElapsedMs;

    /// <summary>
    /// 战斗开始至今的毫秒数：只在 `IsInCombat` 时累加，`Reset` 归零。
    ///
    /// 为什么不直接用 `_clock.ElapsedMs`：它是敌人开始掉血之前的倒计时也在走的时间。真机的
    /// 15 秒倒计时里 `InCombat` 为 false，锚世界时间会让第一个队友支援窗口
    /// （`SimulatedPartySpec.SupportStartMs`）在倒计时里被吃掉一截——"开场 5 秒后给 20 秒增伤"
    /// 变成"开场 5 秒后只剩 10 秒"。所以窗口的相位锚在开打那一刻，与倒计时长短无关。
    /// 它只由 `Advance` 推进（读时不补算），与 `Advance` 切多少刀无关。
    /// </summary>
    public long CombatElapsedMs { get; private set; }

    /// <summary>
    /// 推进模拟时间，并让世界里一切按时间演化的东西跟着走。这是唯一能改变模拟时间的入口，
    /// 推进量与渲染帧数无关。负的 deltaMs 直接抛（与 `VirtualClock` 同一条边界），不做"忽略并记录"——
    /// 静默吞掉会让调用方以为时间真的走了。
    ///
    /// 推进不再按固定步长：内部切成"结算到下一个事件时刻（或排队动作的放出时刻）→ 成批处理该时刻的
    /// 事件 → 再结算"。事件见 `WorldEventKind`，循环见 `AdvanceUntil`。所以同一个目标时刻，
    /// 不管调用方分几刀推进，结果一致；事件时刻上世界一定停过一次。
    ///
    /// 每段结算的演化顺序（它决定同一段里多个读数的一致性）：
    ///   虚拟时钟 → 时间轴窗口 → 复唱组 → 动画锁 → 咏唱 → 状态剩余 → 量谱 → 道具复唱。
    /// 队友伤害按这一段开始那一刻的团辅倍率累计（`AdvanceParty` 在时钟推进之后、其余演化之前取值），
    /// 所以"这一发挂上的团辅"从下一次推进开始计时。
    /// GCD 剩余与充能层数都是复唱组的派生量（见 `RecastState`），所以不单列一步——那正是
    /// "同一批事实两个答案"最容易被写出来的地方。血量不在这里变：它只按场景声明的伤害/治疗
    /// 增减（`ApplyDamage`/`ApplyHeal`），世界不做伤害公式（那需要属性/威力/暴击数据，出界了）。
    /// </summary>
    public long Advance(long deltaMs)
    {
        ArgumentOutOfRangeException.ThrowIfNegative(deltaMs);
        return AdvanceUntil(_clock.ElapsedMs + deltaMs);
    }

    // 放出现在就到点的那几发。两条车道各自判定——它们在真机上本来就不是同一扇门。
    // 返回放出的发数：事件批的收敛判定要把它算进去（"这一毫秒有没有真的发生什么"）。
    private int FireDueQueued()
    {
        var fired = 0;
        if (_hasQueuedGcd && _queuedGcd.FireAtMs <= _clock.ElapsedMs)
        {
            FireQueued(SimulatedActionKind.Gcd);
            fired++;
        }

        if (_hasQueuedOgcd && _queuedOgcd.FireAtMs <= _clock.ElapsedMs)
        {
            FireQueued(SimulatedActionKind.Ogcd);
            fired++;
        }

        return fired;
    }

    private long AdvanceCore(long deltaMs)
    {
        var from = _clock.ElapsedMs;
        var now = _clock.Advance(deltaMs);
        // 战斗时间只在这段推进处于战斗中时走：倒计时那一段不算。它排在其它演化之前，
        // 这样同一段里的支援窗口判定（`PartySupportActive`，读 `CombatElapsedMs`）看到的是推进之后的相位。
        if (IsInCombat)
            CombatElapsedMs += deltaMs;
        // 倒计时是时间，不是场景常量：场景铺一个初值，之后由 `Advance` 推它。
        // 归零后停在 0（"变 null"是宿主/场景的事，世界不替它决定那一刻）。
        // 少了这一步，"15 秒倒计时"在模拟器里永远停在 15000，起手的倒计时锚点（`countdown: 1_500`）
        // 一次都到不了——`--ai-run` 的倒计时阶段就只看得到"归零那一帧"。
        AdvanceCountdown(deltaMs);
        // 队伍抽象排在最先：它读的是"这一段开始时"的团辅状态（提交发生在 Advance 之前）。
        AdvanceParty(from, now);
        // 时间轴窗口排在其余演化之前：这一步里的 DoT 跳伤与复唱要看到同一份"能不能打"。
        AdvanceSchedule(from, now);
        AdvanceRecasts(deltaMs);
        _animationLockMs = MathF.Max(0f, _animationLockMs - deltaMs);
        AdvanceCast(deltaMs);
        AdvanceStatuses(deltaMs);
        // 目标消失的收尾排在 DoT 跳伤之后：跨过消失点的那一步仍要结算消失点之前的跳。
        FinalizeTimelineTargets();
        AdvanceGauge(deltaMs, now);
        AdvanceItemRecasts(deltaMs);
        return now;
    }



    private void AdvanceCountdown(long deltaMs)
    {
        if (_encounter.CountdownRemainingMs is not > 0)
            return;
        _encounter = _encounter with
        {
            CountdownRemainingMs = Math.Max(0, _encounter.CountdownRemainingMs.Value - deltaMs)
        };
    }

    private void StartItemRecast(uint itemId, in SimulatedActionSpec spec)
    {
        var total = PerChargeOf(spec);
        var index = IndexOfKeyOrAppend<ItemRecastState, uint, ItemRecastItemIdSelector>(_itemRecasts, ref _itemRecastCount, itemId,
            new ItemRecastState(itemId, total, 0), "道具复唱表");
        _itemRecasts[index] = new ItemRecastState(itemId, total, 0);
    }

    // 转好了就整条去掉，不留一条"剩余为 0"的记录（读的时候两种写法答案一样，但少一条记录少一处要对齐的地方）。
    private void AdvanceItemRecasts(long deltaMs)
    {
        var write = 0;
        for (var read = 0; read < _itemRecastCount; read++)
        {
            var state = _itemRecasts[read];
            var elapsed = state.ElapsedMs + deltaMs;
            if (elapsed >= state.TotalMs)
                continue;
            _itemRecasts[write++] = state with { ElapsedMs = elapsed };
        }
        _itemRecastCount = write;
    }

    // 道具复唱条目的下标；-1 = 这个道具不在复唱中（从没喝过，或者早就转好了）。
    private int FindItemRecast(uint itemId) =>
        IndexOfKey<ItemRecastState, uint, ItemRecastItemIdSelector>(_itemRecasts, _itemRecastCount, itemId);

    // 值类型键提取器：供定长表泛型特化内联。
    private readonly struct ItemRecastItemIdSelector : IKeySelector<ItemRecastState, uint>
    {
        public uint Select(in ItemRecastState item) => item.ItemId;
    }

    // null = 这个道具不在复唱中（从没喝过，或者早就转好了）。
    private long? ItemRecastElapsedMs(uint itemId)
    {
        var index = FindItemRecast(itemId);
        return index >= 0 ? _itemRecasts[index].ElapsedMs : null;
    }

    /// <summary>
    /// 把 DoT 全局相位设到指定毫秒；只允许在推演前调用，默认 0 不变（世界仍按 3 秒节拍归一化）。
    /// 两个消费者：保真度把相位对齐到日志首跳；训练扰动在训练侧给固定种子偏移。
    /// 评估路径不调用它（不传扰动时相位保持默认），所以两边的口径不混。
    /// </summary>
    public void SetDotTickPhase(long phaseMs)
    {
        var normalized = phaseMs % _dotTickIntervalMs;
        if (normalized < 0)
            normalized += _dotTickIntervalMs;
        _dotTickPhaseMs = normalized;
    }

    /// <summary>
    /// 这一毫秒是否落在时间轴声明的"不可选中"段里。只读 `_schedule`，不判目标：`FightWindow.Untargetable`
    /// 的语义就是"整段战斗的敌人一律选不中"（见 `FightSchedule.WindowAt`）。
    /// </summary>
    private bool IsScheduleUntargetableAt(long atMs) =>
        (_schedule.WindowAt(atMs) & FightWindow.Untargetable) != 0;

    // 状态在这一层只做"剩余量等量递减"与"推进全局 DoT 相位"两件事。
    //
    // 跳伤与到期都不在这里：它们是离散事件（`DotTick`/`BuffExpire`/`DebuffExpire`），由
    // `ProcessDueBatch` 在事件时刻逐条处理。旧实现把"段内每一跳"与"段末一次性移除"混在这段推进里，
    // 于是同一跳会不会被重复计入取决于这一段切了几刀；现在跳伤只认事件，一段切多细都只跳一次。
    //
    // 剩余量夹在 0：到期事件一定会在 `ExpiresAtMs` 那一毫秒之前把状态移除（`AdvanceUntil` 在那里
    // 停过），所以这里不会出现负数；夹 0 只是防御"事件缺席"的旧数据。
    private void AdvanceStatuses(long deltaMs)
    {
        for (var index = 0; index < _statusCount; index++)
        {
            var status = _statuses[index];
            if (status.RemainingMs is not { } remaining)
                continue;
            _statuses[index] = status with { RemainingMs = Math.Max(0, remaining - deltaMs) };
        }

        // 全局 DoT 网格的相位照旧推进：`RemainingDotExpectedDamage` 的"还剩几跳"读它，
        // 而下一跳的时刻是 `现在 + (节拍 − 相位)`。相位在事件时刻正好归零。
        _dotTickPhaseMs = (_dotTickPhaseMs + deltaMs) % _dotTickIntervalMs;
    }

    // 量谱演化：只认时间，不认动作。"歌生效时每 GCD 攒灵魂之声/诗心"是累积规则（`DeclareGaugeRules`），
    // 触发源是提交，不是推进——两者分工不同，别把累积写进这里，否则同一个增量会有两个触发源。
    //
    // 具体怎么推由那个职业的量谱模型说（`JobGaugeModel.AdvanceTime`）：诗人是"歌剩余递减、归零就结束歌"，
    // 别的职业可能是"什么都不做"。世界这一层只负责在正确的时机叫它。
    //
    // 读时不补算：与其余演化步骤同一条口径——只有 `Advance` 会改量谱，未推进时它逐字段不变。
}

