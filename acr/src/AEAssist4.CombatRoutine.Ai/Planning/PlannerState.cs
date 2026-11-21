namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 规划器唯一的可变结构：**可纯值复制**（复制后两份互不影响），且复制**不分配堆内存**。
///
/// <para>
/// 它按契约（<c>docs/contracts/planner-v1.md</c> "状态"）分成七组 + 版本：自己 / 状态 / 执行 / 生存 /
/// 每个敌人 / 环境 / 版本。未知字段带 <see cref="PlanFactConfidence.Unknown"/> 存在，不用乐观默认值顶替。
/// </para>
/// <para>
/// **为什么是一个大 struct 而不是一堆引用类型**：搜索要对状态做成千上万次复制，
/// 任何一次堆分配都会在每决策分配门上炸掉；另外"复制后两份互不影响"在 struct + 内联数组下
/// 是语言保证的，不需要靠人记得写深拷贝。
/// </para>
/// <para>
/// **不要调用默认的 <c>Equals</c>/<c>GetHashCode</c>**：内含 <c>[InlineArray]</c> 表会抛
/// <see cref="NotSupportedException"/>。要比较请用 <see cref="ValueEquals"/>，
/// 要拿键请用 <see cref="ComputeCheapKey"/>。
/// </para>
/// </summary>
public struct PlannerState
{
    // ── 自己 ────────────────────────────────────────────────────────

    /// <summary>当前时刻（战斗毫秒）。</summary>
    public long NowMs;

    /// <summary>
    /// 决策相位用的时钟（毫秒）：**t=0 = 进战斗那一刻**。
    ///
    /// <para>
    /// `NowMs` 在真机上是采样时刻（游戏进程单调时钟，任意大），在模拟器里是"本场从 0 起算"。
    /// 凡是"按周期看相位"的判据（队伍支援窗 `%120s`、DoT 相位 `%45s`）都应当用这个字段 ——
    /// 用 `NowMs` 会让真机与模拟器的相位对不上：模拟器恰好对齐世界团辅窗，真机永远落不进去
    /// （实测真机 `battle-voice`/`radiant-finale` 全程 0 次，模拟器每场 2 次）。
    /// </para>
    /// <para>
    /// **决策层已不再用它做相位落点**：默认 120 秒轴与位策略一并删除后，爆发窗由时间轴直接声明。
    /// 保留它是因为它是纯投影事实（只读诊断面仍会读），删掉会同时改动 `PlannerState` 的纯值契约。
    /// 由投影层填写（`BardStateProjector`），默认 0。
    /// </para>
    /// </summary>
    public long PhaseNowMs;

    /// <summary>实际 GCD 剩余毫秒。</summary>
    public long GcdRemainingMs;

    /// <summary>
    /// GCD 剩余是不是一个**真实读数**（false = 已知，true = 读不到）。
    ///
    /// <para>
    /// **极性是反的（`Unknown` 而不是 `Known`），而且这是刻意的**：这个字段的默认值 `false`
    /// 必须等于"已知"，否则每一个今天直接写 <c>GcdRemainingMs</c> 的调用点（训练夹具、教师、
    /// 全部内核测试）都会在一夜之间变成"GCD 读数未知"，而症状是那些路径上的 GCD 动作全部不合法。
    /// </para>
    /// <para>
    /// **为什么不能只用哨兵值**：`IsGcdReady` 是 `GcdRemainingMs &lt;= 0`，而哨兵
    /// <see cref="PlannerClock.UnknownMs"/> 是 <c>long.MinValue</c>——它 `<c>&lt;= 0</c>` 为真，
    /// 于是"读不到"会被读成"已经就绪"，正是契约禁止的"缺值归一成 0 秒已就绪"。
    /// 而且 <see cref="AdvanceTo"/> 会对 `NowMs + GcdRemainingMs` 求剩余，未知也会被算成 0。
    /// 所以未知必须有一个独立的位，不能挤在数值里。
    /// </para>
    /// </summary>
    public bool GcdRemainingUnknown;

    /// <summary>实际 GCD 时长毫秒。**不是固定 2500**：来自状态与机制，2500 只是诗人基准档。</summary>
    public long GcdDurationMs;

    /// <summary>GCD 是否已经就绪（剩余 0）。**读不到的剩余不算就绪。**</summary>
    public readonly bool IsGcdReady => !GcdRemainingUnknown && GcdRemainingMs <= 0;

    /// <summary>下一个 GCD 就绪的时刻。剩余读不到时返回 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public readonly long NextGcdAtMs => GcdRemainingUnknown ? PlannerClock.UnknownMs : NowMs + GcdRemainingMs;

    /// <summary>动画锁剩余毫秒。</summary>
    public long AnimationLockRemainingMs;

    /// <summary>动画锁剩余是不是一个真实读数（true = 读不到）。同 <see cref="GcdRemainingUnknown"/> 的理由。</summary>
    public bool AnimationLockUnknown;

    /// <summary>
    /// 本帧宿主还能接几个 oGCD（`ExecutionWindow.WeavesThatFit` 的读数）。
    ///
    /// <para>
    /// **只有 <see cref="WeaveCapacityKnown"/> 为真时它才参与判定**，而且"没有读数"必须等于
    /// "不拦"——极性与 <see cref="GcdRemainingUnknown"/> 正好相反。直接写动作的调用点
    /// （教师、内核测试、离线标签）不会填它；若把默认的 0 读成"一格都织不进去"，
    /// 那些路径上的能力技会整批消失。
    /// </para>
    /// <para>
    /// **为什么这条事实必须进状态**：宿主在"GCD 已就绪、周期还在跑"的那一格算出的容量是 0
    /// （`(GcdRemainingMs - 动画锁 - 延迟 - 余量) / 编织预算`），于是"现在就放这发能力技"
    /// 永远交不出去；可它仍在方案里、仍是首步，于是两条 lane 一起空转
    /// （实测复活后整整 10 秒零动作）。读数进状态之后，搜索才能自己排到"下一格再放"，
    /// 而不是每帧重算、再被宿主拒一次。
    /// </para>
    /// </summary>
    public int WeaveSlotsAvailable;

    /// <summary>
    /// <see cref="WeaveSlotsAvailable"/> 是不是宿主的真实读数（false = 没报，不参与判定）。
    /// </summary>
    public bool WeaveCapacityKnown;

    /// <summary>
    /// **开关层**：这一帧算不算在爆发窗里。
    ///
    /// <para>
    /// 它由观测投影填（<c>BardStateProjector.ProjectDurations</c> 按
    /// <see cref="BardBurstWindow.IsOpenAt"/> 算），不是由搜索推出来的——"此刻几点、队伍窗在不在"
    /// 是外部事实，不是决策。搜索只**消费**它：窗外不带目标伤害的能力技里，
    /// <see cref="BardBurstSwitches.IsSwitch"/> 为真的那些一律不进候选域。
    /// </para>
    /// <para>
    /// **为什么不是"关掉就算非法"**：那会让 `IsLegal` 与"这发能不能打"混为一谈，
    /// 而窗外的开关**完全合法**（玩家手按照样打得出去，只是不该由规划器挑）。
    /// 这与归属门 G14 的同一条理由：域里没有它，不等于它不合法。
    /// </para>
    /// <para>
    /// **极性与 <see cref="WeaveCapacityKnown"/> 相反**：默认值必须等于"窗开着"，
    /// 否则教师、内核测试、离线标签这些不填它的路径会一夜之间失去所有爆发开关。
    /// </para>
    /// </summary>
    public bool InBurstWindow;

    /// <summary>
    /// <see cref="InBurstWindow"/> 是不是真实读数（false = 没报，按"窗开着"处理）。
    /// </summary>
    public bool BurstWindowKnown;

    /// <summary>
    /// 两个爆发窗起点之间的间隔（毫秒）；0 = 不知道，歌轴按歌曲复唱的 120 秒周期排。
    ///
    /// <para>
    /// 由投影层从时间轴的爆发时段推（`BardStateProjector`），只用于歌轴：三首歌合计最多 135 秒，
    /// 而相邻爆发窗的间隔可以是 120、130、140 秒——歌要按**这个间隔**排，不是按固定 43/43/34
    /// （间隔一变，三首歌的收尾就从 43/43/34 变成 43-43-44 或 45-45-45 加几秒空窗）。
    /// </para>
    /// <para>
    /// **默认 0 是刻意的**：时间轴缺席（木桩、离线标签、教师）时行为与原来逐位一致，
    /// 不给这些路径喂一条猜出来的周期。
    /// </para>
    /// </summary>
    public long BurstCycleMs;

    /// <summary>
    /// **距下一个爆发窗起点还有多少毫秒**（`0` = 此刻在窗内，`-1` = 无未来窗/没声明）。
    ///
    /// <para>
    /// 语义写死三档，读它之前先看 <see cref="BurstWindowKnown"/>：
    /// <list type="bullet">
    /// <item>`0`：此刻**已声明在窗内**（时间轴 `BurstAllowanceAt` 为 true）；</item>
    /// <item>`&gt;0`：窗外，且距**最近一个未来 `Allowed` 窗起点**的毫秒数；</item>
    /// <item>`-1`：不可知——投影层在时间轴没声明爆发时段（<see cref="BurstWindowKnown"/> 为假）时写 `-1`，
    /// 或声明了但**再没有**未来的 `Allowed` 窗可以等。</item>
    /// </list>
    /// </para>
    /// <para>
    /// **为什么要有它**：窗前一拍（`0 &lt; 距离 ≤ 1 GCD`）与窗内是两种不同的决策处境——前者该攒、
    /// 后者该放。只有 <see cref="InBurstWindow"/> 这个电平位时，整段"窗前"都被读成"窗外"，
    /// 研究侧的桶也就分不出"现在扣住"与"现在离窗还很远"。它只服务**研究侧可见量**
    /// （`PriorityBucket` 的窗距离档）：内核与包不读它做决策，候选域不因它变化；
    /// 但 <see cref="BurstWindowKnown"/> 为真时它是状态身份的一部分（参与
    /// `ValueEquals`/`ComputeCheapKey`）。
    /// </para>
    /// <para>
    /// **唯一的写者是投影层**（`BardStateProjector`）：时间轴是外部声明，不在状态里，所以
    /// <see cref="AdvanceTo"/> 不推它——推进时间不会让它变新鲜，重算由下一次投影完成。
    /// **默认 0 是"偏向可放"的极性**：没投影的路径 `BurstWindowKnown` 为假（等于"不知道"），
    /// 距离本来就不参与 `ValueEquals`/`ComputeCheapKey`。投影层保证 `Known == false ⇒ -1`，
    /// 但 `default(PlannerState)` 的 `0` 只表示"没被投影"——消费前必须先查 `BurstWindowKnown`。
    /// 万一有读者忘了查，`0` 读到的是"在窗里"（与投影层未声明时的 `?? true` 同向），而不是"离窗还有很远"。
    /// </para>
    /// </summary>
    public long NextBurstInMs;

    /// <summary>
    /// 终局爆发：主目标快死了，攒着的资源要尽快花（见 `BardFinalBurst`）。默认 false，
    /// 离线夹具与内核测试不填就是"不进终局爆发"，逐位不变。
    /// </summary>
    public bool InFinalBurst;

    /// <summary>
    /// 起手相位：0 = 没有起手（稳态）、1 = 起手进行中、2 = 起手已完成或已放弃。
    ///
    /// <para>
    /// 与"第几个 GCD"（<see cref="OpenerTargetBurstGcd"/> 的口径）分开记，是因为**起手可以没有终点**：
    /// 玩家可能不装起手、可能第二拍就被机制打断。相位是"这一段还算不算起手"，GCD 序数是
    /// "现在走到第几拍"——只有前者能让"过期就恢复稳态"有一条判据。
    /// </para>
    /// <para>
    /// 默认 0 是刻意的：内核测试、离线标签、教师这些不填它的路径看不到起手，行为逐位不变。
    /// </para>
    /// </summary>
    public byte OpenerPhase;

    /// <summary>
    /// 起手的**目标爆发 GCD 序数**（1 起算）：双团辅（战斗之声 + 光明神）落在第几拍。
    /// 0 = 不起手。`2g100` = 2、`3g100` = 3、`4g100` = 4。
    ///
    /// <para>
    /// 它是"期望"而不是"计划"：消费方只问"这一拍是不是该开双团辅"，不问"下一步该打哪个动作"。
    /// 序数由调用方从 GCD 周期计数减基址算，内核不持有时钟。
    /// </para>
    /// </summary>
    public byte OpenerTargetBurstGcd;

    /// <summary>施法动作 id；0 表示没在读条。</summary>
    public int CastActionId;

    /// <summary>读条剩余毫秒；没在读条为 0。</summary>
    public long CastRemainingMs;

    /// <summary>当前读条是否可打断。</summary>
    public bool CastInterruptible;

    /// <summary>
    /// 每个动作的**成功提交次数**（proc 节拍的输入）。
    ///
    /// <para>
    /// 鹰眼（每 3 次武器技能）与重射（每 5 次）这类确定性节拍按"这个动作自己的第几次提交"判，
    /// 不是按全局命中数。少了这张表，节拍只能恒读成"第 1 次"，于是每次打都成立——
    /// 而症状只是"buff 覆盖率偏高"，任何单条断言都还是绿的。
    /// </para>
    /// <para>
    /// 键是动作 id（0 = 空槽）。容量 <see cref="PlanCapacity.ActionUseCounters"/> 覆盖事实表的
    /// 全部动作；表满时必须**抛**而不是静默不记（否则那条动作的节拍永远是第 1 次）。
    /// </para>
    /// </summary>
    public PlanActionUseTable ActionUseCounts;

    /// <summary>动作提交次数表的已用条数。</summary>
    public int ActionUseCount;

    /// <summary>资源（当前只有一个通用池；按职业拆成具名资源属于后续形状）。</summary>
    public int Resource;

    /// <summary>连击剩余毫秒；0 表示没有连击。</summary>
    public long ComboRemainingMs;

    /// <summary>连击当前步骤。</summary>
    public byte ComboStep;

    // ── 状态（buff/proc/DoT） ───────────────────────────────────────

    /// <summary>自己身上的 buff/proc 表。</summary>
    public PlanStatusSlotTable SelfStatuses;

    /// <summary>自己身上已经用掉的 buff/proc 槽位数。</summary>
    public int SelfStatusCount;

    // ── 执行 ────────────────────────────────────────────────────────

    /// <summary>在途动作表（已提交未生效 + 已生效未确认）。</summary>
    public PlanInFlightTable InFlight;

    /// <summary>在途动作条数。</summary>
    public int InFlightCount;

    /// <summary>上次确认的序号（宿主执行历史里的 `Sequence`）。</summary>
    public long LastConfirmedSequence;

    /// <summary>已提交但还没收到结论的动作数（用于"不许重复补招"）。</summary>
    public readonly int UnsettledCount
    {
        get
        {
            var count = 0;
            for (var index = 0; index < InFlightCount; index++)
            {
                if (InFlight[index].IsUnsettled)
                    count++;
            }

            return count;
        }
    }

    // ── 生存 ────────────────────────────────────────────────────────

    /// <summary>当前 HP。</summary>
    public uint Hp;

    /// <summary>最大 HP。</summary>
    public uint MaxHp;

    /// <summary>当前 MP。</summary>
    public uint Mp;

    /// <summary>护盾百分比（0-100）。</summary>
    public uint ShieldPercent;

    /// <summary>减伤百分比（0-100，按当前生效的最高一档记）。</summary>
    public uint MitigationPercent;

    /// <summary>是否免疫。</summary>
    public bool IsImmune;

    /// <summary>是否死亡。</summary>
    public bool IsDead;

    // ── 每个敌人 ────────────────────────────────────────────────────

    /// <summary>敌人表。</summary>
    public PlanEnemyTable Enemies;

    /// <summary>敌人条数。</summary>
    public int EnemyCount;

    // ── 环境 ────────────────────────────────────────────────────────

    /// <summary>已知环境事件表。</summary>
    public PlanTimelineEventTable TimelineEvents;

    /// <summary>环境事件条数。</summary>
    public int TimelineEventCount;

    /// <summary>当前阶段（0 = 未知/无阶段）。</summary>
    public int Phase;

    /// <summary>战斗终点估计（战斗毫秒）；未知为 <see cref="PlannerClock.UnknownMs"/>。</summary>
    public long CombatEndMs;

    /// <summary>
    /// **距离开怪还有多少毫秒**（倒计时读数）；<see cref="PlannerClock.UnknownMs"/> = 没有倒计时在跑。
    ///
    /// <para>
    /// **为什么这条事实必须进状态**：倒计时期间规划器原本拿不到它，于是每一帧都按"战斗已经开始"
    /// 规划——于是"此刻打这一发"与"再过 N 毫秒打这一发"在搜索里是同一件事。预拉动作那时只能靠
    /// 宿主一段**写死的 1.5 秒窗口**加一个**写死的动作 id** 打出去（`BardOpeners` 里
    /// `stormbite countdown: 1_500`），决策权根本不在规划器手里。读数进状态之后，"什么时候该预拉、
    /// 拉哪一发"才能在搜索里被算出来。
    /// </para>
    /// <para>
    /// **它是"还剩多少"，不是"还剩多久可以动手"**：能不能动手由内核的预拉门判（见
    /// <see cref="Jobs.Bard.BardPlanningKernel"/> 的 <c>PrePullLandingGuardMs</c>），两件事分开才
    /// 不会把"现在离得很远"与"这一发会造成伤害"混成同一个结论。
    /// </para>
    /// </summary>
    public long CountdownRemainingMs;

    /// <summary>
    /// 是否**正在倒计时**（还没开怪）。
    ///
    /// <para>
    /// **极性刻意是"在倒计时里"而不是"没有倒计时"**：默认值 <c>false</c> 必须等于"正常战斗"，
    /// 否则每一个今天直接写 <see cref="NowMs"/> 的调用点（教师、内核测试、全部离线标签）都会在
    /// 一夜之间被当成开怪前——症状是那些路径上的伤害动作整批变非法。
    /// </para>
    /// <para>
    /// 与 <see cref="CountdownRemainingMs"/> 分开的理由：<c>long</c> 的默认值是 0，而 0 的含义是
    /// "倒计时刚好归零"，那恰好是最危险的一档（所有动作都变得合法）。用一个独立的位说清
    /// "到底有没有倒计时这回事"，比让每个读者去和哨兵值比对可靠。
    /// </para>
    /// </summary>
    public bool InCountdown;

    /// <summary>
    /// 开怪时刻（绝对毫秒）= `NowMs + CountdownRemainingMs`；没有倒计时时为
    /// <see cref="PlannerClock.UnknownMs"/>。
    /// </summary>
    public readonly long PullAtMs => InCountdown && PlannerClock.IsKnown(CountdownRemainingMs)
        ? NowMs + CountdownRemainingMs
        : PlannerClock.UnknownMs;

    // ── 量谱（职业无关的具名槽表） ──────────────────────────────────

    /// <summary>
    /// 量谱字段表。职业无关：字段身份由 <see cref="PlanGaugeField"/> 给出，
    /// 状态结构体不因加职业而变形状。
    ///
    /// <para>
    /// 它必须在状态里、不能放在求解器旁边：量谱变化改变动作的合法性（军神期间才有完美音调、
    /// 灵魂之声够了才有光辉箭），所以"量谱不同"的两个状态必须是**不同的状态**——
    /// 否则搜索会把"灵魂之声 100"与"灵魂之声 0"当成同一个节点缓存，第二条分支直接被吃掉。
    /// </para>
    /// </summary>
    public PlanGaugeSlotTable GaugeSlots;

    /// <summary>量谱字段槽位数。</summary>
    public int GaugeSlotCount;

    /// <summary>按字段身份查量谱槽位下标；找不到返回 -1。</summary>
    public readonly int IndexOfGaugeField(PlanGaugeField field)
    {
        for (var index = 0; index < GaugeSlotCount; index++)
        {
            if (GaugeSlots[index].Field == (int)field)
                return index;
        }

        return -1;
    }

    /// <summary>
    /// 读一个量谱字段的值。**字段不存在与字段值为 0 必须分开**：
    /// 返回 <c>false</c> 表示"这个状态里没有这个字段"，不是"它是 0"。
    /// </summary>
    public readonly bool TryGetGauge(PlanGaugeField field, out int value)
    {
        var index = IndexOfGaugeField(field);
        if (index < 0)
        {
            value = 0;
            return false;
        }

        value = GaugeSlots[index].Value;
        return true;
    }

    /// <summary>
    /// 写一个量谱字段：有就改，没有就追加。返回是否写成功
    /// （表满时返回 <c>false</c>，**不覆盖任何已有字段**——静默覆盖会让搜索看到错的状态）。
    /// </summary>
    public bool SetGauge(PlanGaugeField field, int value, long expiresAtMs, PlanFactStamp stamp)
    {
        var index = IndexOfGaugeField(field);
        if (index < 0)
        {
            if (GaugeSlotCount >= PlanCapacity.GaugeSlots)
                return false;
            index = GaugeSlotCount++;
            GaugeSlots[index].Field = (int)field;
        }

        GaugeSlots[index].Set(value, expiresAtMs, stamp);
        Versions = Versions.WithNextState();
        return true;
    }

    /// <summary>战斗状态位。</summary>
    public bool IsCombatEnded;

    /// <summary>玩家是否被锁行动（演出/点名）。</summary>
    public bool IsActionLocked;

    /// <summary>
    /// 义务表：每条未了义务占一格（种类 / 主体 / 窗口 / 完成状态）。
    ///
    /// <para>
    /// 义务是**跨时间**的事实（"这个窗口内必须打出这一发"），所以它必须进状态：
    /// 只放在求解器里当计数器的话，"同一个状态"会因为义务进度不同而被缓存成同一个节点，
    /// 于是已经完成的义务会被重做、未完成的会被漏掉。
    /// </para>
    /// <para>
    /// <b>为什么从单个 `ulong` 位图换成表</b>：位图只回答"第 i 条做完了没有"，
    /// 而义务真正要回答的还有"它什么时候截止"（没有它，`ObligationDeadline` 事件与
    /// 对应等待都没有生产者）和"它是哪一条"（没有它，不可行证据只能匿名，而契约要求点名）。
    /// 三件事压成一个位，就是三条缺口共同的形状。
    /// </para>
    /// </summary>
    public PlanObligationTable Obligations;

    /// <summary>义务表的已用条数。</summary>
    public int ObligationCount;

    // ── 版本 ────────────────────────────────────────────────────────

    /// <summary>四个版本的缓存键分量。</summary>
    public PlanStateVersions Versions;

    /// <summary>
    /// 复制出一个**互不影响**的新状态。因为整棵树都是值类型（含内联数组），
    /// `this` 的赋值语义就是深拷贝——这里只是把这件事写成一个有名字的操作。
    /// </summary>
    public readonly PlannerState Clone() => this;

    /// <summary>推进到某个已知时刻（只动时间与由此必然变化的剩余量）。</summary>
    public void AdvanceTo(long atMs)
    {
        if (atMs < NowMs)
            throw new ArgumentOutOfRangeException(nameof(atMs), atMs, "Time never goes backwards in the planner.");
        // 未知剩余**不参与推进**：`Remaining` 对未知到期会抛，而"未 + 增量"仍然是未知。
        // 保留 `Unknown` 位与（已无意义的）数值，绝不让未知被算成 0——那会把"读不到"变成"已就绪"。
        if (!GcdRemainingUnknown)
            GcdRemainingMs = PlannerClock.Remaining(NowMs + GcdRemainingMs, atMs);
        if (!AnimationLockUnknown)
            AnimationLockRemainingMs = PlannerClock.Remaining(NowMs + AnimationLockRemainingMs, atMs);
        // 倒计时随推进一起走。**到点不清位**：`InCountdown` 说的是"这一帧的观测有没有倒计时"，
        // 它由投影决定（下一帧宿主不再报倒计时，投影就把它关掉）；搜索内部把时间推过开怪点
        // 只说明"那之后已经开打了"，动作集因此自然变宽——这正是要的，光靠计数不清位
        // 会让"推进到开怪之后"这一步仍然受预拉门约束，于是搜索永远等不到开打。
        if (InCountdown && PlannerClock.IsKnown(CountdownRemainingMs))
            CountdownRemainingMs = PlannerClock.Remaining(NowMs + CountdownRemainingMs, atMs);
        CastRemainingMs = PlannerClock.Remaining(NowMs + CastRemainingMs, atMs);
        ComboRemainingMs = PlannerClock.Remaining(NowMs + ComboRemainingMs, atMs);
        NowMs = atMs;
        Versions = Versions.WithNextState();
    }

    /// <summary>战斗是否在给定时刻之前就已经结束（终点未知时按"没结束"处理并保持未知）。</summary>
    public readonly bool HasCombatEndedBy(long atMs) =>
        IsCombatEnded || (PlannerClock.IsKnown(CombatEndMs) && atMs >= CombatEndMs);

    /// <summary>
    /// 给定时刻、给定主体，是否落在一条**更窄的已声明可攻击区间**里。
    ///
    /// <para>
    /// 返回 <c>null</c> 表示"时间轴没有对此作任何声明"——这是绝大多数状态的常态，
    /// 此时可攻击性只看敌人槽位自己的读数。<b>只有时间轴真的宣布过区间**且宣布的是这个主体**</b>
    /// 时它才返回 true/false。
    /// </para>
    /// <para>
    /// **为什么必须返回可空而不是布尔**：把"没有声明"当成"不可攻击"会让所有没有时间轴的
    /// 状态变成零合法动作（那是把缺陷换成另一个缺陷）；当成"可攻击"又会让声明失效。
    /// 两者是不同的知识状态，必须能区分开。
    /// </para>
    /// <para>
    /// <b>为什么主体必须参与判定。</b> <see cref="PlanTimelineEvent.Subject"/> 的文档把它定义为
    /// "这条事件对谁生效"，`PlanTargetId.None` 才表示对整个环境生效。一开场有两只敌人时，
    /// "A 现在无敌"与"B 现在能打"完全可能同时成立。若只按时刻判，给 A 声明的窗口会把
    /// 打 B 的动作也挡掉——那是**多挡**，比少挡更难发现：读数上"窗口正在生效"，
    /// 而实际后果是整段时间里两只都打不了。反过来把 `Subject` 全忽略又会回到
    /// "两条不相干的声明互相污染"。所以只把**声明给这个主体**或**声明给整个环境**的窗口算进来。
    /// </para>
    /// <para>
    /// 判定顺序是先取**所有**相关已声明区间的并，再看 <paramref name="atMs"/> 在不在并里：
    /// 一场战斗可以有多个可攻击区间（破防窗口、转阶段窗口），各条声明之间是**或**的关系，
    /// 不是"取最后一条"也不是"取交集"。也正因如此，一条区间不能因为另一条存在而被忽略。
    /// </para>
    /// <para>
    /// 只认**可靠**戳（<see cref="PlanFactStamp.IsReliable"/>）：估计出来的窗口可以拿来排序候选，
    /// 但不能否决一次合法动作——那等于用一个猜测去证明"这一发打不到"。
    /// </para>
    /// </summary>
    /// <param name="atMs">要判定的时刻。</param>
    /// <param name="subject">
    /// 这条动作打的是谁。传 <see cref="PlanTargetId.None"/> 表示"不区分主体"——
    /// 那时只把**对整个环境声明**（`Subject` 也是 `None`）的窗口算进来。
    /// </param>
    public readonly bool? IsInsideDeclaredTargetableWindow(long atMs, PlanTargetId subject)
    {
        var declared = false;
        for (var index = 0; index < TimelineEventCount; index++)
        {
            var slot = TimelineEvents[index];
            if (slot.Kind != PlanTimelineEventKind.TargetableWindow || !slot.Stamp.IsReliable)
                continue;

            // 只认"声明给这个主体"或"声明给整个环境"的窗口。`None` 是环境级。
            if (!slot.Subject.IsNone && !slot.Subject.Equals(subject))
                continue;

            declared = true;

            // 区间是**半开**的 [AtMs, EndMs)：两端各归一段，不会在接缝处同时属于两个区间。
            //
            // **终点必须按"这次声明有没有给出一个可用的终点"读，而不是按"这个字段已知吗"读。**
            // `PlanTimelineEvent.EndMs` 的默认值是 `0`，而 `PlannerClock.IsKnown(0)` 为真——
            // 于是一个忘了填 `EndMs` 的 `TargetableWindow` 会被读成"窗口在 0 处就关了"，
            // **从那一刻起所有敌对动作永久非法**，且没有任何报错。写漏一个字段就让整场战斗
            // 一发伤害打不出，而症状（"方案里没有一个敌对动作"）离根因很远。
            //
            // `EndMs < AtMs` 同理：按字面读它不含任何时刻，却仍会把 `declared` 立成真、
            // 从而吞掉"没有声明"那个 `null`。
            //
            // 两种情形都按"终点未知 ⇒ 从这一刻起一直开着"读。取这个方向而不是"整条声明作废"，
            // 是因为作废会让一条畸形声明**悄悄消失**（`declared` 不立、退回 `null`），
            // 那与"世界什么都没说"无法区分，缺口反而藏得更深。
            var end = PlannerClock.IsKnown(slot.EndMs) && slot.EndMs > slot.AtMs
                ? slot.EndMs
                : long.MaxValue;
            if (atMs >= slot.AtMs && atMs < end)
                return true;
        }

        return declared ? false : null;
    }

    /// <summary>
    /// 给定时刻、给定主体，是否落在一条**已声明的不可选中区间**里。
    ///
    /// <para>
    /// 与 <see cref="IsInsideDeclaredTargetableWindow"/> 的关系是"否定式 vs 肯定式"，不是补集：
    /// 那个方法回答"时间轴有没有说这一段能打"，本方法回答"时间轴有没有说这一段打不到"。
    /// 两条都可以沉默，沉默就是"不知道"——不是"能打"也不是"不能打"。
    /// </para>
    /// <para>
    /// <b>为什么返回布尔而不是可空。</b> 这里的调用方（`IsLegal` 里的生效时刻判定）只需要
    /// "有没有一条可靠的声明说此刻打不到"。没有声明时它不该否决动作，而"没有声明"与
    /// "有声明且此刻能打"在<em>这个方向上</em>是同一个后果（放行），所以不必区分。
    /// 区分它们的地方是<see cref="IsInsideDeclaredTargetableWindow"/>那一侧，那里
    /// "没声明"与"声明了但不在窗内"后果相反。
    /// </para>
    /// <para>
    /// 只认**可靠**戳（<see cref="PlanFactStamp.IsReliable"/>）：估计出来的窗口可以拿来排序候选，
    /// 但不能否决一次合法动作——用一个猜测证明"这一发打不到"，比不判更糟。
    /// </para>
    /// <para>
    /// 主体口径与可攻击区间一致：`Subject` 是 <see cref="PlanTargetId.None"/> 的声明对整个环境生效；
    /// 否则只对**这个**主体生效。开场两只敌人时"A 升空"不该把打 B 的技能也挡掉。
    /// </para>
    /// </summary>
    /// <param name="atMs">要判定的时刻（生效时刻，不是可提交时刻）。</param>
    /// <param name="subject">这条动作打的是谁；<see cref="PlanTargetId.None"/> 表示不区分主体。</param>
    public readonly bool IsInsideDeclaredUntargetableWindow(long atMs, PlanTargetId subject)
    {
        for (var index = 0; index < TimelineEventCount; index++)
        {
            var slot = TimelineEvents[index];
            if (slot.Kind != PlanTimelineEventKind.UntargetableWindow || !slot.Stamp.IsReliable)
                continue;

            if (!slot.Subject.IsNone && !slot.Subject.Equals(subject))
                continue;

            // 半开区间 [AtMs, EndMs)，与可攻击区间同一口径。
            //
            // 终点不可用（未知、或 EndMs <= AtMs）时按 **long.MaxValue** 读，即"从这一刻起一直关着"。
            // 取这个方向的理由与可攻击区间那边**相反**，是有意的：在可攻击区间上把畸形声明
            // 读成"永远开着"会让窗口失效；在这里读成"永远关着"会让整场没有敌对动作。
            // 后者看起来更危险，但它只会发生在**声明本身已经畸形**的时候，而畸形声明最该
            // 显形的方式就是立刻停手；相反地，"读成永远开着"等于把一条写坏的声明静默降级成
            // 不存在的声明——那才是查不出来的那一类。
            var end = PlannerClock.IsKnown(slot.EndMs) && slot.EndMs > slot.AtMs
                ? slot.EndMs
                : long.MaxValue;
            if (atMs >= slot.AtMs && atMs < end)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 给定时刻是否落在一条**已声明的锁行动区间**里（含等待）。
    ///
    /// <para>
    /// 与 <see cref="PlanConstraintKind.ActionLock"/> 同一语义、不同远近：那条约束描述
    /// "此刻已经被锁住"（当前帧事实），本方法读的是时间轴声明的**将来**区间。
    /// 两条都成立时后果相同（什么都不许做），所以调用方可以只判一次。
    /// </para>
    /// <para>
    /// 锁行动是**环境级**的：时间轴说"整段不能行动"时不区分面向谁，因此这里不看
    /// <see cref="PlanTimelineEvent.Subject"/>。这不是省事——按主体判会让"A 的锁"漏掉
    /// "打 B 的动作"，而锁的来源通常是玩家自己的状态（被击倒、过场），与环境里的敌人无关。
    /// </para>
    /// <para>
    /// 同样只认可靠戳，终点口径与 <see cref="IsInsideDeclaredUntargetableWindow"/> 一致（未知按一直关着）。
    /// </para>
    /// </summary>
    public readonly bool IsInsideDeclaredActionLockWindow(long atMs)
    {
        for (var index = 0; index < TimelineEventCount; index++)
        {
            var slot = TimelineEvents[index];
            if (slot.Kind != PlanTimelineEventKind.ActionLockWindow || !slot.Stamp.IsReliable)
                continue;

            var end = PlannerClock.IsKnown(slot.EndMs) && slot.EndMs > slot.AtMs
                ? slot.EndMs
                : long.MaxValue;
            if (atMs >= slot.AtMs && atMs < end)
                return true;
        }

        return false;
    }

    /// <summary>
    /// 从 <paramref name="fromMs"/> 起的下一条**已声明里程碑**时刻（严格晚于 <paramref name="fromMs"/>），
    /// 没有则返回 <see cref="PlannerClock.UnknownMs"/>。
    ///
    /// <para>
    /// "里程碑"指会改变合法性的那些：不可选中窗口两端、锁行动窗口两端、阶段切换、战斗终点。
    /// 伤害/击退不在其中——它们不改变"能不能出手"，把它们算进来只会让视界在无谓的地方变长。
    /// </para>
    /// <para>
    /// <b>为什么需要它。</b> 固定视界在"决策信息在下一次爆发"这类情形下结构性地看不见：
    /// 第二次爆发在 140 000 ms，而视界是 37 500 ms，于是"该攒还是该花"这个判断在跨越
    /// 里程碑之前的每一帧都只有一个答案。把视界按里程碑切一刀，就只需要在里程碑之前的
    /// 那一帧跨过去，而不需要把每一帧的视界都拉到几分钟。
    /// </para>
    /// <para>
    /// 只认可靠戳：用一条估计出来的里程碑去拉长视界，会让搜索预算花在一个可能不存在的时刻上。
    /// </para>
    /// </summary>
    public readonly long NextDeclaredMilestoneAfter(long fromMs)
    {
        var earliest = PlannerClock.UnknownMs;
        for (var index = 0; index < TimelineEventCount; index++)
        {
            var slot = TimelineEvents[index];
            if (!slot.IsUsed || !slot.Stamp.IsReliable)
                continue;

            switch (slot.Kind)
            {
                case PlanTimelineEventKind.UntargetableWindow:
                case PlanTimelineEventKind.ActionLockWindow:
                case PlanTimelineEventKind.TargetableWindow:
                    if (slot.AtMs > fromMs && (!PlannerClock.IsKnown(earliest) || slot.AtMs < earliest))
                        earliest = slot.AtMs;
                    if (slot.EndMs > fromMs && (!PlannerClock.IsKnown(earliest) || slot.EndMs < earliest))
                        earliest = slot.EndMs;
                    break;

                case PlanTimelineEventKind.PhaseChange:
                case PlanTimelineEventKind.CombatEnd:
                    if (slot.AtMs > fromMs && (!PlannerClock.IsKnown(earliest) || slot.AtMs < earliest))
                        earliest = slot.AtMs;
                    break;

                default:
                    break;
            }
        }

        return earliest;
    }

    /// <summary>搜索视界：战斗终点与调用方给的视界取小。</summary>
    public readonly long HorizonOf(long requestedHorizonMs) =>
        PlannerClock.IsKnown(CombatEndMs) && CombatEndMs < requestedHorizonMs ? CombatEndMs : requestedHorizonMs;

    /// <summary>
    /// 登记一条义务。**表满时返回 false，不抛**——义务来自环境（时间轴宣布"这里必须防击退"），
    /// 在帧内抛等于把战斗停下。"没登记上"必须由调用方记成缺口，不能当成"这个窗口没有义务"。
    ///
    /// <para>
    /// 同 <see cref="PlanConstraintKind"/> + 同一主体 + 同一起点视为**同一条**（重复登记是 no-op，
    /// 返回 true）：时间轴每帧都可能重新宣布同一个窗口，反复登记会把表撑满。
    /// </para>
    /// </summary>
    public bool TryAddObligation(
        PlanConstraintKind kind,
        int subject,
        long startMs,
        long endMs,
        PlanFactStamp stamp,
        int requiredCount = 0)
    {
        if (!kind.IsObligationKind())
            throw new ArgumentOutOfRangeException(nameof(kind), kind, "Only obligations belong in the obligation table.");

        // **累计型义务只能走 [`TryAddTargetObligation`]。**
        //
        // 这里不能接受
        // `TryAddObligation(TargetObligation, subject: 7406, …, requiredCount: 2)` ——
        // 于是"签名里没有动作 id 参数"只在**一个**入口上成立，通用门照样能把一个动作 id
        // 写进 `Subject`，而它随后会进不可行证据的标签与 `PlanEvidenceParty.FromSubject`。
        // 这样通用门仍然能踩到。`RequiredCount` 的校验只拦"次数对不对"，拦不住"主体是什么"。
        //
        // 所以在通用门上**直接拒绝**这一格：它的主体与次数无法在同一个 `int` 上区分，
        // 而区分它们的责任不该交给调用方记得传哪个参数。
        if (kind == PlanConstraintKind.TargetObligation)
        {
            throw new ArgumentOutOfRangeException(
                nameof(kind), kind,
                "Register a target obligation through TryAddTargetObligation: its subject is a count, "
                + "so this entry point would let a caller store an action id there.");
        }

        return TryAddObligationCore(kind, subject, startMs, endMs, stamp, requiredCount);
    }

    /// <summary>
    /// 登记一条**目标面义务**：窗口内至少要有 <paramref name="requiredCount"/> 次效果落在敌对目标上。
    ///
    /// <para>
    /// 单独一个入口而不是让调用方传 <c>subject: 0</c> 去凑：这一格的"主体"是**次数**，
    /// 而次数为 0 在语义上是"一条永不失败的义务"，必须当场拒绝。给一个不说"动作 id"的签名，
    /// 调用方就没法把动作 id 误填进去——那是这一格唯一要避免的错。
    /// </para>
    /// <para>
    /// 窗口必须**整段**落在已知未来里：`startMs` 早于 <see cref="NowMs"/> 意味着有一部分窗口
    /// 已经过去，而"已经过去的那部分里我有没有落地过效果"这个事实状态里没有记录
    /// （它是历史，不是状态）。那种义务会被立即判成错过，这比"少要求几次"更诚实。
    /// </para>
    /// </summary>
    public bool TryAddTargetObligation(
        int requiredCount,
        long startMs,
        long endMs,
        PlanFactStamp stamp)
    {
        if (requiredCount < 1)
            throw new ArgumentOutOfRangeException(
                nameof(requiredCount), requiredCount,
                "A target obligation must require at least one landed effect.");
        // **直接走私有核，不经过 `TryAddObligation`。**
        // 那条公共入口会拒绝 `TargetObligation`（见那里的说明），
        // 所以这里若再调它就成了"新入口被自己的守卫挡住"。
        return TryAddObligationCore(
            PlanConstraintKind.TargetObligation,
            requiredCount,
            startMs,
            endMs,
            stamp,
            requiredCount);
    }

    // 真正的登记逻辑。两个公共入口共用它，语义只有一份。
    private bool TryAddObligationCore(
        PlanConstraintKind kind,
        int subject,
        long startMs,
        long endMs,
        PlanFactStamp stamp,
        int requiredCount)
    {
        if (!PlannerClock.IsKnown(startMs) || !PlannerClock.IsKnown(endMs) || endMs <= startMs)
            throw new ArgumentOutOfRangeException(nameof(endMs), endMs, "An obligation needs a known, non-empty window.");

        var existing = IndexOfObligation(kind, subject, startMs, endMs);
        if (existing >= 0)
            return true;

        if (ObligationCount >= PlanCapacity.Obligations)
            return false;

        Obligations[ObligationCount].Reset(kind, subject, startMs, endMs, stamp, requiredCount);
        ObligationCount++;
        Versions = Versions.WithNextState();
        return true;
    }

    /// <summary>按 (种类, 主体, 起点, 终点) 查义务下标；找不到返回 -1。</summary>
    public readonly int IndexOfObligation(PlanConstraintKind kind, int subject, long startMs, long endMs)
    {
        for (var index = 0; index < ObligationCount; index++)
        {
            var slot = Obligations[index];
            if (slot.Kind == kind && slot.Subject == subject && slot.StartMs == startMs && slot.EndMs == endMs)
                return index;
        }

        return -1;
    }

    /// <summary>按 (种类, 主体) 查**第一条**义务下标；找不到返回 -1。诊断与证据用。</summary>
    public readonly int IndexOfObligationBySubject(PlanConstraintKind kind, int subject)
    {
        for (var index = 0; index < ObligationCount; index++)
        {
            var slot = Obligations[index];
            if (slot.Kind == kind && slot.Subject == subject)
                return index;
        }

        return -1;
    }

    /// <summary>
    /// 把窗口已经过去、仍未满足的义务标成 <see cref="PlanObligationState.Missed"/>，返回标了几条。
    ///
    /// <para>
    /// **判据是状态自己的时钟（<see cref="NowMs"/>），不是调用方传的时刻。** 用调用方的时刻会让
    /// "未来窗口"被标成错过：`NowMs = 5 000` 时传 `50 000`，一条 `[10 000, 20 000)` 的义务
    /// 就会被判错过，而它其实还没开始——于是"还来得及"与"已经废了"同时为真。
    /// 状态自己的时钟只有一个，错过与否必须由它决定。
    /// </para>
    /// <para>
    /// **不删除**：错过是**不可行证据**，删掉它就等于把"Why 不可行"这件事一起删了。
    /// </para>
    /// </summary>
    public int MarkMissedObligations()
    {
        var marked = 0;
        for (var index = 0; index < ObligationCount; index++)
        {
            var slot = Obligations[index];
            if (slot.IsSatisfied || slot.State == PlanObligationState.Missed || !slot.IsMissedAt(NowMs))
                continue;
            slot.State = PlanObligationState.Missed;
            Obligations[index] = slot;
            marked++;
        }

        if (marked > 0)
            Versions = Versions.WithNextState();
        return marked;
    }

    /// <summary>求值器写回义务进度之后调用一次：递增状态版本（进度变了，缓存必须失效）。</summary>
    public void MarkObligationsChanged() => Versions = Versions.WithNextState();
    /// <summary>还有几条未满足、且窗口尚未过去的义务。</summary>
    public readonly int OutstandingObligationCount(long atMs)
    {
        var count = 0;
        for (var index = 0; index < ObligationCount; index++)
        {
            var slot = Obligations[index];
            if (!slot.IsSatisfied && !slot.IsMissedAt(atMs))
                count++;
        }

        return count;
    }

    /// <summary>还有几条已经错过（不可行证据的来源）。</summary>
    public readonly int MissedObligationCount
    {
        get
        {
            var count = 0;
            for (var index = 0; index < ObligationCount; index++)
            {
                if (Obligations[index].State == PlanObligationState.Missed)
                    count++;
            }

            return count;
        }
    }
    /// <summary>按生命周期身份查敌人在表中的下标；找不到返回 -1。</summary>
    public readonly int IndexOfEnemy(PlanTargetId identity)
    {
        for (var index = 0; index < EnemyCount; index++)
        {
            if (Enemies[index].Identity.Equals(identity) && !identity.IsNone)
                return index;
        }

        return -1;
    }

    /// <summary>按动作 id 查复唱槽位下标；找不到返回 -1。</summary>
    public readonly int IndexOfRecastGroup(int groupKey)
    {
        for (var index = 0; index < RecastGroupCount; index++)
        {
            if (RecastGroups[index].GroupKey == groupKey)
                return index;
        }

        return -1;
    }

    /// <summary>某个动作已经被成功提交了几次；没提交过返回 0。</summary>
    public readonly int ActionUseCountOf(int actionId)
    {
        for (var index = 0; index < ActionUseCount; index++)
        {
            if (ActionUseCounts[index].ActionId == actionId)
                return ActionUseCounts[index].Count;
        }

        return 0;
    }

    /// <summary>
    /// 记一次成功提交。表满时**抛**：静默不记会让那条动作的 proc 节拍永远停在第 1 次，
    /// 而症状只是"buff 覆盖率偏高"。
    /// </summary>
    public void RecordActionUse(int actionId)
    {
        for (var index = 0; index < ActionUseCount; index++)
        {
            if (ActionUseCounts[index].ActionId != actionId)
                continue;
            ActionUseCounts[index].Count++;
            Versions = Versions.WithNextState();
            return;
        }

        if (ActionUseCount >= PlanCapacity.ActionUseCounters)
        {
            throw new InvalidOperationException(
                $"PlanCapacity.ActionUseCounters is {PlanCapacity.ActionUseCounters} but the planner has already "
                + $"recorded {ActionUseCount} distinct actions; proc counters would silently stop advancing.");
        }

        ActionUseCounts[ActionUseCount++] = new PlanActionUseCounter { ActionId = actionId, Count = 1 };
        Versions = Versions.WithNextState();
    }

    /// <summary>自己的复唱组表。</summary>
    public PlanRecastSlotTable RecastGroups;

    /// <summary>复唱组条数。</summary>
    public int RecastGroupCount;

    /// <summary>这个状态里是否还有未结算的在途动作。</summary>
    public readonly bool HasInFlight
    {
        get
        {
            for (var index = 0; index < InFlightCount; index++)
            {
                if (InFlight[index].IsUsed)
                    return true;
            }

            return false;
        }
    }

    /// <summary>
    /// 逐字段比较（不能用默认 <c>Equals</c>：内联数组会抛）。只比较**影响决策**的字段：
    /// 版本分量与"只用于诊断"的时间戳不在内，避免"同一个可行动状态因为时刻不同被判成两个"。
    /// </summary>
    public readonly bool ValueEquals(in PlannerState other)
    {
        if (GcdRemainingMs != other.GcdRemainingMs || GcdDurationMs != other.GcdDurationMs
            || GcdRemainingUnknown != other.GcdRemainingUnknown)
            return false;
        if (AnimationLockRemainingMs != other.AnimationLockRemainingMs
            || AnimationLockUnknown != other.AnimationLockUnknown)
            return false;
        if (CastActionId != other.CastActionId || CastRemainingMs != other.CastRemainingMs)
            return false;
        if (WeaveSlotsAvailable != other.WeaveSlotsAvailable || WeaveCapacityKnown != other.WeaveCapacityKnown)
            return false;

        if (InBurstWindow != other.InBurstWindow || BurstWindowKnown != other.BurstWindowKnown)
            return false;
        // 窗距离只在**知道**的时候比：`BurstWindowKnown` 为假时它是 -1（或者根本没被投影过的默认 0），
        // 比它等于拿"没读到的数"判两个状态不同。`ComputeCheapKey` 用同一条件，单向约定仍然成立。
        if (BurstWindowKnown && NextBurstInMs != other.NextBurstInMs)
            return false;
        // 起手相位进相等判定：同一个 GCD 剩余、但"起手进行中"与"起手已过期"的候选域不同
        // （双团辅只在目标那拍开），少比这两项会把两种状态合成一个节点。
        if (OpenerPhase != other.OpenerPhase || OpenerTargetBurstGcd != other.OpenerTargetBurstGcd)
            return false;
        // 倒计时进相等判定：同一场内"还剩 1 200 ms"与"还剩 900 ms"的合法动作集不同
        // （预拉窗口按动作自己的落地延迟算），所以它们是**不同的节点**。少比这一项，
        // 搜索会把"早一点开怪"那条分支当成同一个节点吃掉。
        if (InCountdown != other.InCountdown || CountdownRemainingMs != other.CountdownRemainingMs)
            return false;
        if (Resource != other.Resource || ComboRemainingMs != other.ComboRemainingMs || ComboStep != other.ComboStep)
            return false;
        if (Hp != other.Hp || Mp != other.Mp || ShieldPercent != other.ShieldPercent || IsDead != other.IsDead)
            return false;        if (IsCombatEnded != other.IsCombatEnded || IsActionLocked != other.IsActionLocked)
            return false;
        // 义务：条数 + 逐格（种类/主体/窗口/状态）。只比条数会让"同样两条、不同进度"
        // 被判成同一个节点，于是已完成的义务被重做。
        if (ObligationCount != other.ObligationCount)
            return false;

        for (var index = 0; index < ObligationCount; index++)
        {
            var left = Obligations[index];
            var right = other.Obligations[index];
            if (left.Kind != right.Kind || left.Subject != right.Subject)
                return false;
            if (left.StartMs != right.StartMs || left.EndMs != right.EndMs)
                return false;
            if (left.State != right.State)
                return false;
            // **累计型的进度也要比。** 只比 `State` 会让"打了一发目标技能"与"还没打"
            // 判成同一个节点——于是搜索会把"已经落过一次地"的分支当成"还没落地"重走一遍，
            // 而两次落地的次数上限永远达不到，义务在真实域上静默地永不可能满足。
            if (left.RequiredCount != right.RequiredCount || left.Progress != right.Progress)
                return false;
        }
        if (SelfStatusCount != other.SelfStatusCount || RecastGroupCount != other.RecastGroupCount)
            return false;
        if (EnemyCount != other.EnemyCount || InFlightCount != other.InFlightCount)
            return false;

        // proc 节拍的相位：同一个动作"打过 2 次"与"打过 4 次"在下一次提交上给出不同的结论
        // （鹰眼每 3 次、重射每 5 次），所以它是状态的一部分。
        if (ActionUseCount != other.ActionUseCount)
            return false;

        for (var index = 0; index < ActionUseCount; index++)
        {
            if (ActionUseCounts[index].ActionId != other.ActionUseCounts[index].ActionId
                || ActionUseCounts[index].Count != other.ActionUseCounts[index].Count)
            {
                return false;
            }
        }

        // 环境：不比较这一组，后果是"同一场内阶段不同"或"战斗终点不同"的两个状态
        // 被判成同一个节点——搜索会把已知的终结时刻当成没有，于是把动作排到战斗结束之后。
        if (TimelineEventCount != other.TimelineEventCount || Phase != other.Phase || CombatEndMs != other.CombatEndMs)
            return false;

        // 事件表的**内容**也必须比，不能只比条数。
        //
        // 只比条数的后果与上面那句同形：两个"条数相同、事件不同"的状态被判成同一个节点。
        // 那意味着把事件真正填进状态之后，搜索**仍然看不见它们**——读数上一切正常，
        // 而"已知的环境事件影响决策"这句话始终不成立。这一条是
        // `PlanEnvironmentStarts` 那族"机制密集"起点能咬住的前提。
        //
        // `Stamp` 也进比较：`IsEnemyActionable` 只用**可靠戳**的窗口做硬判定
        // （估计值不许进硬可行性，与 `PlanEnemySlot.IsActionable` 同一条规矩），
        // 于是"同一个窗口，一个观测得到、一个只是估计"是两个不同的状态。
        for (var index = 0; index < TimelineEventCount; index++)
        {
            var left = TimelineEvents[index];
            var right = other.TimelineEvents[index];
            if (left.Kind != right.Kind || left.AtMs != right.AtMs || left.EndMs != right.EndMs)
                return false;
            if (!left.Subject.Equals(right.Subject) || left.Stamp != right.Stamp)
                return false;
        }

        // 减伤与免疫是派生读数，进特征行但不进 ValueEquals；
        // 而 CastInterruptible 是独立事实，参与比较避免"可打断"与"不可打断"同形。
        if (CastInterruptible != other.CastInterruptible)
            return false;

        // 量谱：字段数必须相等，且逐个字段比。只比 `Value` 不够——剩余时间与"凭什么可信"
        // 同样改变后续的合法性（军神还有 1 ms 与还有 10 s 不是同一个状态）。
        if (GaugeSlotCount != other.GaugeSlotCount)
            return false;

        for (var index = 0; index < GaugeSlotCount; index++)
        {
            var left = GaugeSlots[index];
            var right = other.GaugeSlots[index];
            if (left.Field != right.Field || left.Value != right.Value)
                return false;
            if (left.ExpiresAtMs != right.ExpiresAtMs || left.Stamp != right.Stamp)
                return false;
        }

        for (var index = 0; index < SelfStatusCount; index++)
        {
            if (!SlotEquals(SelfStatuses[index], other.SelfStatuses[index]))
                return false;
        }

        for (var index = 0; index < RecastGroupCount; index++)
        {
            var left = RecastGroups[index];
            var right = other.RecastGroups[index];
            // 单次时长与满层数必须比：它们是 `ConsumeCharge` 与"还要多久"的输入，
            // 而技能速度会改 `PerChargeMs`。只比层数与下一层时刻，
            // 会让"同一层数、不同单次时长"的两个复唱槽判成相同（这是一个真实出现过的漏项）。
            if (left.GroupKey != right.GroupKey || left.Charges != right.Charges || left.NextChargeAtMs != right.NextChargeAtMs)
                return false;
            if (left.PerChargeMs != right.PerChargeMs || left.MaxCharges != right.MaxCharges)
                return false;
        }

        for (var index = 0; index < EnemyCount; index++)
        {
            var left = Enemies[index];
            var right = other.Enemies[index];
            if (!left.Identity.Equals(right.Identity) || left.IsTargetable != right.IsTargetable || left.IsInvulnerable != right.IsInvulnerable)
                return false;

            // 血量与身上的状态/DoT 快照。只比"可攻击/免疫"时"还有 3 跳的 DoT"与"没挂 DoT"
            // 同形——DoT 还剩几跳直接决定要不要补、以及补哪一发；血量则决定"这一个还值不值得打"。
            if (left.Hp != right.Hp || left.HasKnownHp != right.HasKnownHp)
                return false;

            for (var status = 0; status < PlanCapacity.EnemyStatusesPerEnemy; status++)
            {
                var leftStatus = left.Statuses[status];
                var rightStatus = right.Statuses[status];
                if (leftStatus.StatusId != rightStatus.StatusId
                    || leftStatus.Stacks != rightStatus.Stacks
                    || leftStatus.ExpiresAtMs != rightStatus.ExpiresAtMs)
                {
                    return false;
                }

                // DoT 快照（锁定时刻 + 增伤倍率 + 暴击/直击的发动率与倍率）必须比：同一个到期时刻、
                // 不同锁定倍率的两个状态，每跳伤害不同，最优动作可能就不同（补一发 vs 不补）。
                if (!leftStatus.DotSnapshot.ValueEquals(rightStatus.DotSnapshot))
                    return false;
            }
        }

        for (var index = 0; index < InFlightCount; index++)
        {
            var left = InFlight[index];
            var right = other.InFlight[index];
            if (left.State != right.State || !left.Action.SameIdentityAs(right.Action))
                return false;
        }

        return true;
    }

    // 状态槽位比较：只比决策相关字段。
    // DoT 快照进比较的理由与敌人表里那段相同；自己身上的 DoT（例如反伤/自伤类）同样按快照结算。
    private static bool SlotEquals(in PlanStatusSlot left, in PlanStatusSlot right) =>
        left.StatusId == right.StatusId
        && left.Stacks == right.Stacks
        && left.ExpiresAtMs == right.ExpiresAtMs
        && left.DotSnapshot.ValueEquals(right.DotSnapshot);

    /// <summary>
    /// 一个**便宜的**状态键（用于搜索去重与缓存桶）。它不追求全局唯一，
    /// 只把最常变的几个整数折进一个 long；真正的相等判定一律走 <see cref="ValueEquals"/>。
    ///
    /// <para>
    /// 它与 <see cref="ValueEquals"/> 的**单向**约定是硬要求：
    /// <c>ValueEquals</c> 为真 ⇒ 本键必须相等。反向不要求（本键可以撞，撞了就退化成一次
    /// <c>ValueEquals</c> 复检）。所以凡是进了 <see cref="ValueEquals"/> 的分量，这里都必须有；
    /// 反过来则可以少——少掉那些"几乎不变"的（阶段、战斗终点）能省一点时间，但**省掉的必须是
    /// 真不常变的**，否则缓存桶会退化成一堆同键节点。
    /// </para>
    /// </summary>
    public readonly long ComputeCheapKey()
    {
        var hash = 1469598103934665603UL;
        hash = Mix(hash, (ulong)GcdRemainingMs);
        hash = Mix(hash, (ulong)GcdDurationMs);
        hash = Mix(hash, GcdRemainingUnknown ? 1UL : 0UL);
        hash = Mix(hash, (ulong)AnimationLockRemainingMs);
        hash = Mix(hash, AnimationLockUnknown ? 1UL : 0UL);
        hash = Mix(hash, (ulong)WeaveSlotsAvailable);
        hash = Mix(hash, WeaveCapacityKnown ? 1UL : 0UL);
        hash = Mix(hash, InBurstWindow ? 1UL : 0UL);
        hash = Mix(hash, BurstWindowKnown ? 1UL : 0UL);
        // 与 `ValueEquals` 同一条件：不知道窗距离时不混进去（否则"未知"会因为默认值不同被判成两个键）。
        hash = Mix(hash, BurstWindowKnown ? (ulong)NextBurstInMs : 0UL);
        hash = Mix(hash, OpenerPhase);
        hash = Mix(hash, OpenerTargetBurstGcd);
        hash = Mix(hash, (ulong)CastActionId);
        hash = Mix(hash, (ulong)CastRemainingMs);
        hash = Mix(hash, (ulong)Resource);
        hash = Mix(hash, (ulong)Hp);
        hash = Mix(hash, (ulong)Mp);
        // 下面这五项是 `ValueEquals` 比了、而这个键此前漏掉的。漏掉它们时本键仍满足
        // "`ValueEquals` 为真 ⇒ 键相等"（单向约定只要求这个方向），所以四处缓存桶一直没出问题；
        // 但**用它做搜索去重就会误剪**：同一格"护盾 20 %"与"护盾 0 %"、"连击第 2 步"与"第 1 步"
        // 折成同一个键，剪掉的是一条真的不同的分支。补进来只让键更细，单向约定只会更容易成立。
        hash = Mix(hash, (ulong)ComboRemainingMs);
        hash = Mix(hash, (ulong)ComboStep);
        hash = Mix(hash, (ulong)ShieldPercent);
        hash = Mix(hash, IsDead ? 1UL : 0UL);
        hash = Mix(hash, IsCombatEnded ? 1UL : 0UL);
        hash = Mix(hash, IsActionLocked ? 1UL : 0UL);
        hash = Mix(hash, (ulong)SelfStatusCount);
        hash = Mix(hash, (ulong)EnemyCount);
        hash = Mix(hash, (ulong)InFlightCount);
        hash = Mix(hash, (ulong)ObligationCount);
        for (var index = 0; index < ObligationCount; index++)
        {
            var slot = Obligations[index];
            hash = Mix(hash, (ulong)(byte)slot.Kind);
            hash = Mix(hash, (ulong)(uint)slot.Subject);
            hash = Mix(hash, (ulong)slot.StartMs);
            hash = Mix(hash, (ulong)slot.EndMs);
            hash = Mix(hash, (ulong)(byte)slot.State);
            hash = Mix(hash, (ulong)(uint)slot.RequiredCount);
            hash = Mix(hash, (ulong)(uint)slot.Progress);
        }
        hash = Mix(hash, (ulong)RecastGroupCount);
        hash = Mix(hash, (ulong)ActionUseCount);
        hash = Mix(hash, (ulong)Phase);
        hash = Mix(hash, (ulong)CombatEndMs);
        // 倒计时进键（`ValueEquals` 比了它，单向约定要求这里必须有）。
        hash = Mix(hash, InCountdown ? 1UL : 0UL);
        hash = Mix(hash, (ulong)CountdownRemainingMs);
        hash = Mix(hash, (ulong)TimelineEventCount);

        // 事件内容也进键：`ValueEquals` 比了它，这里就必须有它（单向约定）。
        // 只混条数会让"同一时刻、不同种类"的两个状态撞进同一个桶——单向约定被破坏，
        // 而症状只是缓存桶变大，看不出来。
        for (var index = 0; index < TimelineEventCount; index++)
        {
            var slot = TimelineEvents[index];
            hash = Mix(hash, (ulong)(byte)slot.Kind);
            hash = Mix(hash, (ulong)slot.AtMs);
            hash = Mix(hash, (ulong)slot.EndMs);
            hash = Mix(hash, (ulong)slot.Subject.LifecycleOrdinal);
            hash = Mix(hash, slot.Subject.ObjectId);
            hash = Mix(hash, (ulong)(byte)slot.Stamp.Origin);
            hash = Mix(hash, (ulong)(byte)slot.Stamp.Confidence);
        }

        hash = Mix(hash, CastInterruptible ? 1UL : 0UL);
        hash = Mix(hash, (ulong)GaugeSlotCount);
        for (var index = 0; index < SelfStatusCount; index++)
        {
            hash = Mix(hash, SelfStatuses[index].StatusId);
            hash = Mix(hash, (ulong)SelfStatuses[index].ExpiresAtMs);
            hash = Mix(hash, (ulong)SelfStatuses[index].DotSnapshot.ComputeCheapKey());
        }

        for (var index = 0; index < RecastGroupCount; index++)
        {
            hash = Mix(hash, (ulong)RecastGroups[index].GroupKey);
            hash = Mix(hash, (ulong)RecastGroups[index].Charges);
            hash = Mix(hash, (ulong)RecastGroups[index].NextChargeAtMs);
        }

        for (var index = 0; index < ActionUseCount; index++)
        {
            hash = Mix(hash, (ulong)ActionUseCounts[index].ActionId);
            hash = Mix(hash, (ulong)ActionUseCounts[index].Count);
        }

        for (var index = 0; index < GaugeSlotCount; index++)
        {
            hash = Mix(hash, (ulong)GaugeSlots[index].Field);
            hash = Mix(hash, (ulong)(uint)GaugeSlots[index].Value);
            hash = Mix(hash, (ulong)GaugeSlots[index].ExpiresAtMs);
        }

        for (var index = 0; index < EnemyCount; index++)
        {
            hash = Mix(hash, (ulong)Enemies[index].Identity.LifecycleOrdinal);
            hash = Mix(hash, Enemies[index].Identity.ObjectId);
            hash = Mix(hash, Enemies[index].Hp);
            // 敌人身上"还能不能打"的两项 `ValueEquals` 比了，键也必须比：
            // 一个刚变成不可选中的目标与一个还打得到的，后续能做的事完全不同。
            hash = Mix(hash, Enemies[index].IsTargetable ? 1UL : 0UL);
            hash = Mix(hash, Enemies[index].IsInvulnerable ? 1UL : 0UL);
            hash = Mix(hash, Enemies[index].HasKnownHp ? 1UL : 0UL);

            // 敌人身上的 DoT 快照也进键：`ValueEquals` 比了它，键就必须有它，
            // 否则"同一到期时刻、不同锁定倍率"的两个状态会撞进同一个桶（单向约定被破坏）。
            for (var status = 0; status < PlanCapacity.EnemyStatusesPerEnemy; status++)
            {
                var slot = Enemies[index].Statuses[status];
                if (!slot.IsUsed)
                    continue;
                hash = Mix(hash, slot.StatusId);
                hash = Mix(hash, (ulong)slot.ExpiresAtMs);
                hash = Mix(hash, (ulong)slot.Stacks);
                hash = Mix(hash, (ulong)slot.DotSnapshot.ComputeCheapKey());
            }
        }

        return (long)hash;
    }

    // FNV-1a 的 64 位混合；纯算术，与区域设置/平台无关。
    private static ulong Mix(ulong hash, ulong value)
    {
        hash ^= value;
        return unchecked(hash * 1099511628211UL);
    }

    /// <summary>按契约的七组判一遍"哪些组还是未知"（诊断入口；未接线的组一律报未知）。</summary>
    public readonly PlannerStateGroups UnknownGroups()
    {
        var groups = PlannerStateGroups.None;
        if (GcdDurationMs <= 0)
            groups |= PlannerStateGroups.Self;
        if (SelfStatusCount == 0)
            groups |= PlannerStateGroups.Statuses;
        if (RecastGroupCount == 0)
            groups |= PlannerStateGroups.Recasts;
        if (EnemyCount == 0)
            groups |= PlannerStateGroups.Enemies;
        if (TimelineEventCount == 0 && !PlannerClock.IsKnown(CombatEndMs))
            groups |= PlannerStateGroups.Environment;
        return groups;
    }
}
