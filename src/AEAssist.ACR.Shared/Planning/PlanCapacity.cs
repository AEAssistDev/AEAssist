namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 内核所有**固定容量**的唯一出处。P0 的状态容器必须是"复制不分配"的纯值，
/// 所以每一处线性存储都要一个先算好的上界；把这些数字集中在一个类型里，
/// 才能保证"状态有多大"只有一个答案，而不是散在十几个字段声明上各写一遍。
///
/// <para>
/// 这些数字是**容量**不是**策略**：超过容量一律按"截断 + 显式缺口"处理（记
/// <see cref="PlanFactConfidence.Unknown"/> 或直接抛），绝不静默丢事实。
/// </para>
/// </summary>
public static class PlanCapacity
{
    /// <summary>自己身上跟踪的 buff/proc 条数上限。</summary>
    public const int SelfStatuses = 16;

    /// <summary>
    /// 自己的复唱组/充能条数上限。
    ///
    /// <para>
    /// **这个数字必须装得下事实表里的全部不同组键**，否则 <see cref="PlannerState"/> 的初始化
    /// 会少写几个组——而"少写一个组"的症状是那条动作在推演里**没有冷却**，可以连打，
    /// 且不会有任何断言变红（旧值 12 装不下诗人的 22 个键，静默丢了 10 个，
    /// 其中一个正是 1 秒复唱的 Perfect Pitch）。
    /// </para>
    /// <para>
    /// 24 = 诗人今天的 22 个键（GCD 组 57、Bloodletter 组 9、以及 20 个
    /// <c>100 + 动作 id</c> 的独占组）留 2 格余量；门禁测试
    /// <c>EveryRecastGroupInTheFactTableIsRepresentable</c> 在事实表新增组键而这里没跟上时会红。
    /// </para>
    /// <para>
    /// 每格 <see cref="PlanRecastSlot"/> 实测 32 字节，24 格 = 768 字节，
    /// 比 12 格多花 384 字节。P1 修复轮又加了动作提交计数表（40 格 × 8 字节 = 320）
    /// 与一个量谱字段（+24）及义务表（8 格 × 40 = 320）。`PlannerState` 现为 **6992 字节**（85.35%），
    /// 距 <see cref="StateByteBudget"/> 的 95% 线（7782）还有 790 字节，距 90% 线（7372）还有 380。
    /// </para>
    ///
    /// <para>
    /// **2026-11-04 那 768 字节是从填充里捡回来的，不是降容量换来的**：`PlanStatusSlot` 原来按
    /// "语义分组"排字段（`uint | long | byte | ulong | bool | stamp | snapshot`），72 字节里有 16 字节
    /// 是纯对齐填充。这个槽位在状态里出现 48 次（自身 16 + 8 目标 × 每目标 4），所以只重排字段
    /// （小字段凑满 8 字节、大结构放最后）就把它压到 56 字节，48 × 16 = 768 全部落回预算。
    /// **判据不是"猜对齐"，是 `PlannerStatePurityTests.StateStaysWithinByteBudget` 的实测读数**——
    /// 以后再往状态里加字段，先跑那条用例看数字，不要按"加了几个 int 就是 +多少字节"推。
    /// </para>
    ///
    /// <para>
    /// **义务表那一格是 40 而不是 32 字节**：`TargetObligation` 需要 `RequiredCount` 与
    /// `Progress` 两个 `int`（累计语义），8 格因此从 256 涨到 320。改数字时要重新量，
    /// 不要按"加两个 int 就是 +8"推——结构体对齐把 32 抬到了 40。
    /// </para>
    /// </summary>
    public const int RecastGroups = 24;

    /// <summary>
    /// 量谱字段槽位上限。
    ///
    /// <para>
    /// 16 = 诗人 **12** 个真实字段（见 <see cref="PlanGaugeField"/>，不含 <c>None</c>）留 4 格余量，够第二职业在
    /// 不加容量的前提下先落地一版。**不是"越多越好"**：这张表内联在
    /// <see cref="PlannerState"/> 里，每格 24 字节，16 格就是 384 字节，
    /// 是要从 8 KiB 预算里真金白银让出来的。
    /// </para>
    /// <para>
    /// 门禁测试 <c>EveryGaugeFieldInTheFactTableIsRepresentable</c> 在"事实表声明了新字段而这里没跟上"
    /// 或"字段数超过容量"时红——与 <see cref="RecastGroups"/> 同一条理由：少一格 = 那个量在推演里恒 0，
    /// 而 `SetGauge` 表满时是**返回 false**，不抛也不报。
    /// </para>
    /// </summary>
    public const int GaugeSlots = 16;

    /// <summary>
    /// 每个敌人身上跟踪的 DoT/状态条数上限。
    ///
    /// <para>
    /// **2026-11-03 从 8 降到 4，为的是把 <see cref="Enemies"/> 从 4 抬到 8。**
    /// 实测 `PlannerState` 当时 7568 字节（预算 8192、95% 线 7782），
    /// 单个 <see cref="PlanEnemySlot"/> 624 字节，其中状态表 8×72 = 576。
    /// 两条路算下来：8 目标 × 8 状态 = +2496（超预算），
    /// 8 目标 × 4 状态 = 2688 对 2496，净 **+192**，总 7760，落在 95% 线下。
    /// </para>
    /// <para>
    /// 4 条够用的理由：诗人在单个目标身上只有**两条**自己的 DoT（烈毒咬箭 1200 / 狂风蚀箭 1201），
    /// 再多两条余量给别的 debuff。真正需要"很多状态"的是**多目标**，而那件事
    /// 由 <see cref="Enemies"/> 那一维承担——每个目标 4 条 × 8 个目标比 8 条 × 4 个目标更有用：
    /// 多目标场景里决定打法的是"哪个目标还挂着我的 DoT"，不是"单个目标身上有几条"。
    /// </para>
    /// </summary>
    public const int EnemyStatusesPerEnemy = 4;

    /// <summary>
    /// 跟踪"每个动作成功提交了几次"的条数上限（proc 采样的语义键要用它当同刻序号）。
    ///
    /// <para>
    /// 40 = 事实表的**全部动作**。这一条曾经是 16，按"声明了 proc 概率的那 7 条动作
    /// （97 / 106 / 3560 / 7406 / 7407 / 16495 / 25783）余量 9 格"定的，理由是
    /// "真正要问这是第几次提交的只有那几条"。
    /// </para>
    /// <para>
    /// <b>那个理由与 <see cref="PlannerState.RecordActionUse"/> 的实际行为不符。</b>
    /// 计数对所有动作生效（门禁 <c>TheUseCounterAdvancesForActionsWithoutStatuses</c>
    /// 钉住这一点，理由写在 <c>BardPlanningKernel.ApplyStatuses</c>：用了几次只有一个答案，
    /// 不该因为这一发顺带挂了什么而改变）。于是任何走过 16 条以上**不同**动作的深搜
    /// 都会在 <see cref="PlannerState.RecordActionUse"/> 里抛，症状是"计划一个都交不出来"
    /// —— 实测 12 格视界 × 800µs 预算下 216 次尝试里 204 次撞在这里。
    /// </para>
    /// <para>
    /// 40 格 × 8 字节 = 320 字节。按整表定容量是刻意的：容量比消费者的需要窄，
    /// 就会在"消费者其实已经更宽"之后才炸，而炸的位置离原因很远。
    /// </para>
    /// <para>
    /// 容量不足时 <see cref="PlannerState.RecordActionUse"/> **抛**，不静默不记：
    /// 不记的那条动作，随机键的序号永远停在第 1 次，症状只是"buff 覆盖率偏高"。
    /// 门禁测试 <c>EveryActionInTheFactTableIsRepresentable</c> 与 <c>ProcGatedActionCountMatchesTheCapacity</c>
    /// 在事实表变动而这里没跟上时红。
    /// </para>
    /// </summary>
    public const int ActionUseCounters = 40;
    /// <summary>
    /// 状态里跟踪的义务条数上限。
    ///
    /// <para>
    /// 8 = "一个窗口里同时欠着几件事"的合理上界（防击退 + 减伤覆盖 + 一次指定动作 + 一次触发）。
    /// 每格 <see cref="PlanObligationSlot"/> 实测 **40** 字节，8 格 = 320 字节；
    /// <see cref="PlannerState"/> 现 **6992** 字节（85.35%），95% 线 7782，距 90% 线（7372）还有 380 字节。
    /// 新增字段前先看 `PlannerStatePurityTests.StateStaysWithinByteBudget` 的实测占用，别按字段数推。
    /// </para>
    /// <para>
    /// 超容量时 <see cref="PlannerState.TryAddObligation"/> **返回 false**（不抛）：
    /// 义务来自环境（时间轴宣布"这里必须防击退"），抛在帧内等于把战斗停下。
    /// 但"没登记上"必须可观测——调用方要把它记成一条缺口，而不是当成"这个窗口没有义务"。
    /// </para>
    /// </summary>
    public const int Obligations = 8;
    /// <summary>
    /// 一次冲突检测最多收几条冲突对。
    ///
    /// <para>
    /// 8 是"一组硬约束里同时有几对互相矛盾"的合理上界。装不下时 `DetectConflicts` 的
    /// `truncated` 出参为真，于是"我只看到这么多"与"只有这么多"不同形——
    /// 契约要求截断可观测，不能靠"数组够大"当保障。
    /// </para>
    /// </summary>
    public const int ConstraintConflicts = 8;
    /// <summary>
    /// 跟踪的敌人条数上限。
    ///
    /// <para>
    /// **2026-11-03 从 4 抬到 8**（用户提出：实际战斗可能有多个目标，
    /// 但通常从第 3 个开始就是临时小怪，一般用 AoE 处理、甚至可以不铺 DoT）。
    /// 8 是"够用且不再涨"的档：更多目标的价值集中在 AoE，而 AoE 只关心"有几个、离多远"，
    /// 不关心第 9 个是谁。
    /// </para>
    /// <para>
    /// 槽位**按最大血量降序**排（见 <c>BardPlannerBridge</c> 的投影），所以前两个位置就是
    /// 副本的"主目标 / 副目标"，第 3 位起是 AoE 群体。排序是稳定的：血量相同时按
    /// <c>ObjectId</c> 升序定序（<see cref="PlanTargetId.LifecycleOrdinal"/> 用于槽内身份排序），
    /// 保证确定性定序，避免同一帧两次投影给出不同下标。
    /// </para>
    /// <para>
    /// 与 <see cref="EnemyStatusesPerEnemy"/> 的取舍写在那一边：两个维度的乘积受
    /// <see cref="StateByteBudget"/> 约束，抬这一维就得降另一维。
    /// </para>
    /// </summary>
    public const int Enemies = 8;

    /// <summary>已知环境事件（伤害/击退/可攻击区间边界）条数上限。</summary>
    public const int TimelineEvents = 32;

    /// <summary>在途动作槽位数上限（已提交未生效 + 已生效未确认）。</summary>
    public const int InFlight = 4;

    /// <summary>约束集里内联的约束条数上限。</summary>
    public const int Constraints = 32;

    /// <summary>一次等待生成最多接受多少个"有意义时刻"作为输入。</summary>
    public const int MeaningfulInstants = 64;

    /// <summary>一次等待生成最多产出多少个候选（默认策略下的硬上界）。</summary>
    public const int WaitCandidates = 8;

    /// <summary>
    /// 一个状态最多能有多少个候选动作（GCD + oGCD + 道具 + 药水 + 等待）。
    /// 内核的 <see cref="IPlanningKernel.CandidateActions"/> 与 oracle 的候选缓冲都用它定尺寸；
    /// 超过它**必须**报告截断（该方法的 <c>truncated</c> 出参），否则一次缩水的搜索会自称穷举。
    /// </summary>
    public const int CandidateActions = 64;

    /// <summary>不可行证据里最多列举多少条冲突方。</summary>
    public const int ConflictParties = 4;

    /// <summary>一个规划结果最多携带多少条不可行证据。</summary>
    public const int InfeasibilityEvidence = 4;

    /// <summary>
    /// 一次转移最多保留多少条结算事件（`PlanEventLog` 的默认容量）。
    ///
    /// <para>
    /// 128 的来历：最粗的一次推进是"整首歌走完"，45 秒里有 14 次诗心判定；
    /// 双 DoT 打满 4 个敌人时 45 秒各 15 跳 = 120 跳，加上到期与充能
    /// 会略微超过 128。**所以这个数不是"够用"，是"超出即该换更细的切片"**：
    /// 收集器满了会置 `Overflowed`，调用方必须据此知道"我看到的不是全部"，
    /// 而不是把 128 当成一次推进的事件上限。
    /// </para>
    /// </summary>
    public const int EmittedEvents = 128;

    /// <summary>
    /// 状态结构的**字节预算**（P0 的设计约束，不是运行时检查）。超过它就说明某处把
    /// 一个定点问题写成了"每帧复制一张大表"，P5 的每决策分配门会先撞在这里。
    /// <para>
    /// <see cref="PlannerState"/> 现值 **6992 字节**（85.35%：距 90% 线 7372 还有 380、距 95% 线 7782 还有 790）。
    /// 2026-11-04 之前是 7760（94.73%、余量 22），那 768 字节是重排 <see cref="PlanStatusSlot"/>
    /// 字段顺序、消掉对齐填充捡回来的（详见 <see cref="RecastGroups"/> 的说明），**没有降任何一维容量**。
    /// </para>
    /// <para>
    /// 字节预算与余量只在此处统一维护，任何新增字段必须先跑
    /// `PlannerStatePurityTests.StateStaysWithinByteBudget`（它实测 `Unsafe.SizeOf&lt;PlannerState&gt;()`）。
    /// **判据是那条用例的读数，不是本注释里的数字**——注释会落后于结构体，用例不会。
    /// </para>
    /// </summary>
    public const int StateByteBudget = 8 * 1024;
}
