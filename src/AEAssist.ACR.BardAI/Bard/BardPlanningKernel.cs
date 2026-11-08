using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.CombatRoutine.Ai;

namespace AEAssist.ACR.BardAI.Bard;

/// <summary>
/// 诗人机制核 v1：把 <see cref="BardActionTable"/> 与 <see cref="BardMechanics"/> 组合成
/// <see cref="IPlanningKernel"/>。
///
/// <para>
/// 时间口径是这个类型最主要的内容，也是它与玩具机制的关键差别：
/// </para>
/// <list type="bullet">
/// <item><description><b>生效时刻不等于提交时刻。</b>瞬发动作的生效时刻是 <c>NowMs + 动画锁</c>，
/// 读条动作是 <c>NowMs + 读条时长</c>。机制约束全部落在生效时刻上。</description></item>
/// <item><description><b>GCD 从生效时刻起算</b>，不是从提交时刻。用一个固定 2 500 的 GCD 去算"下一次 GCD 什么时候好"
/// 会让技能速度完全失效。</description></item>
/// <item><description><b>连投两发 oGCD 的生效时刻必须不同</b>，相隔一个动画锁。若两发都"立刻生效"，
/// 搜索会认为它们可以无限连投。</description></item>
/// </list>
/// </summary>
public sealed class BardPlanningKernel : IPlanningKernel
{
    private readonly long _horizonMs;
    private readonly long _animationLockMs;
    private readonly PlanConstraintSet? _constraints;

    /// <summary>候选域上的战术剪枝开关；离线求上界时关掉，见构造器文档。</summary>
    private readonly bool _pruneCandidateDomain;

    /// <summary>
    /// 给一个目标铺 DoT 时，它至少要还能跳出这么多跳（4 跳 = 12 秒）。
    ///
    /// <para>
    /// 取 4 是因为它是两条 DoT 里**更宽**的那一档下限（烈毒咬箭 4 跳、鸣神箭 5 跳），
    /// 也就是这条门只会否掉"明显跳不完"的情形（目标只剩一两跳的空间），
    /// 不会替估值决定"这一发值不值得"。门槛再抬就会变成第二套策略判据，
    /// 而那正是 `docs/ai-acr/negative-results.md` 记着的坑。
    /// </para>
    /// </summary>
    private const int MinimumDotTicks = 4;

    /// <summary>
    /// 预拉保护期：**会命中目标的动作**，它的伤害生效时刻必须落在开怪前最后这么多毫秒之内。
    ///
    /// <para>
    /// 这一条是硬约束："倒计时还剩 300 ms 之前就把 Boss 拉起来"是不允许的。
    /// </para>
    /// </summary>
    private const long PrePullLandingGuardMs = 300;

    /// <summary>
    /// "按下技能 → 伤害真正生效"的延迟：真机上这段大约一到一秒半。
    ///
    /// <para>
    /// **为什么必须显式建模**：事实表里诗人所有 GCD 的 `CastMs` 都是 0（瞬发武器技能没有读条），
    /// 于是"生效时刻 = 当前时刻"在数据上看着是对的，实际不是——按下与伤害落地之间隔着动画锁、
    /// 服务端结算与回包。少了这一段，任何"提前按下去、让伤害卡在开怪那一瞬落地"的预拉
    /// 都无法表达，只能靠宿主写死一个 1.5 秒窗口。
    /// </para>
    /// <para>
    /// **1 200 这个值是从观测反推的，不是拍的**：玩家普遍把第一发 DoT 压在倒计时剩 1.5 秒左右，
    /// 而判据要求伤害不能在还剩 300 ms 之前落地。两者相减正好 1 200 ms ⇒
    /// "剩 1 500 ms 时按下 ⇒ 1 200 ms 后落地 ⇒ 落在剩 300 ms 的位置"，恰好踩在线上被允许；
    /// 再早（剩 1 600 ms 按下）就会被这条门拒掉。
    /// </para>
    /// </summary>
    private const long PrePullLandingDelayMs = 1_200;

    /// <summary>构造诗人内核。</summary>
    /// <param name="horizonMs">搜索视界。</param>
    /// <param name="animationLockMs">默认动画锁（事实表里每个动作自带，这个只是兜底）。</param>
    /// <param name="constraints">可选约束集；给了就真的生效。</param>
    /// <param name="pruneCandidateDomain">
    /// 是否启用候选域上的启发式剪枝（爆发窗外不带开关、锚序、绝峰箭资源门、切歌门、完美音调层数门、
    /// 碎心箭留存门、续期门）。
    ///
    /// <para>
    /// 这些门是**给在线规划器省时间**的战术偏好，不是"合法/非法"——它们全部只放在候选域，
    /// 玩家手按照样打得出。离线求上界时必须关掉：一个被剪掉的域再搜也不是最优解，而"上界"
    /// 这个词的意义正是"不被战术偏好裁掉任何合法选择"。默认 true，保持既有生产路径逐字节不变。
    /// </para>
    /// </param>
    public BardPlanningKernel(
        long horizonMs,
        long animationLockMs = 600,
        PlanConstraintSet? constraints = null,
        bool pruneCandidateDomain = true)
    {
        if (horizonMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(horizonMs), horizonMs, "The horizon must be positive.");
        if (animationLockMs <= 0)
            throw new ArgumentOutOfRangeException(nameof(animationLockMs), animationLockMs, "The animation lock must be positive, otherwise time would not advance.");
        _horizonMs = horizonMs;
        _animationLockMs = animationLockMs;
        _constraints = constraints;
        _pruneCandidateDomain = pruneCandidateDomain;
    }

    /// <inheritdoc />
    public PlanConstraintSet? Constraints => _constraints;

    /// <summary>
    /// 本内核的机制模型哈希：直接取自 <see cref="BardModelHash.Current"/>。
    ///
    /// <para>
    /// 让内核自报而不是让调用方去调 <c>WithModelHash</c>，是把"模型版本进缓存键"做成**代码**的唯一办法：
    /// 一个没人调用的 helper 等于不存在的联结（<see cref="IPlanningKernel.Constraints"/> 的文档
    /// 把这条失效方式写得很清楚，模型分量是同一个形状）。
    /// </para>
    /// </summary>
    public ulong ModelHash => BardModelHash.Current;
    /// <summary>
    /// **环境标识哈希**：折的是**构造期常量**——视界与动画锁。
    ///
    /// <para>
    /// 这个无状态形式看不见 <see cref="PlannerState"/>，所以它折不了"敌人数量、身份、
    /// 可打性、时间轴"这些真正住在状态里的环境事实。那些走
    /// <see cref="EnvironmentHashAt"/>——本类型覆写了它，`PlanOracle` 也调它。
    /// 这里只保留"同一个内核上恒定"的那部分，作为带状态那份的基底。
    /// </para>
    /// <para>
    /// **不折 `constraints.ConstraintVersion`**：约束集已经通过
    /// <see cref="PlanStateVersions.WithConstraints"/> 独占 <c>ConstraintVersion</c> 那一位，
    /// 再折一次会让"约束变了"同时表现为两个分量变化，于是 `PlanReplanTrigger`
    /// 逐分量比对时 `EnvironmentChanged` 永远被 `ConstraintsChanged` 抢先命中——
    /// 一个量进两个键位，且把真正的环境变化掩盖掉。
    /// </para>
    /// <para>
    /// **不折 `NowMs`**：那是进度不是环境，折进去会让每帧都"变了"，缓存永不命中。
    /// </para>
    /// <para>
    /// 返回非 0 是关键：0 的语义是"这个内核不声明环境版本"，会被跳过。
    /// 所以先按基准值起算，保证任何一次真实计算都不落到 0。
    /// </para>
    /// </summary>
    public ulong EnvironmentHash
    {
        get
        {
            // FNV-1a 起手值；它不是 0，因此"算过"与"没算"可分。
            var hash = 2166136261UL;

            hash = Fold(hash, (ulong)_horizonMs);
            hash = Fold(hash, (ulong)_animationLockMs);

            return hash;
        }
    }

    /// <summary>
    /// **这一帧看到的环境哈希**：在 <see cref="EnvironmentHash"/> 的基底上再折状态里的环境事实。
    ///
    /// <para>
    /// 折进来的是三样：敌人数量、时间轴事件条数、以及每个敌人的身份与可打性。契约把"环境"
    /// 定义成"阶段、未来可攻击区间、已知伤害/击退事件、战斗终点估计"，前两项与时间轴表同源，
    /// 阶段今天还没有生产写入点（`PlannerState.Phase` 的注释承认这一点）。
    /// </para>
    /// <para>
    /// <b>不折 `CombatEndMs`，尽管契约把"战斗终点估计"算进环境。</b>理由是它在两条路径上
    /// 都不是"环境"：
    /// </para>
    /// <list type="bullet">
    /// <item><description>生产投影（`BardStateProjector` 走 `EmptyUnknown`）把它留成
    /// `UnknownMs`——那是一个常量，折进去等于折 0，不携带任何信息。</description></item>
    /// <item><description>夹具与求解器路径把它收成 `min(CombatEndMs, horizonMs)`
    /// （`PlannerState.HorizonOf`），于是它退化成**视界**，而视界那一半已经由无状态那份
    /// 折过 `_horizonMs` 了。</description></item>
    /// </list>
    /// <para>
    /// 折一个恒为 <see cref="PlannerClock.UnknownMs"/> 的字段只会让哈希看起来更"完整"，
    /// 而它一个 bit 的信息都没多。
    /// </para>
    /// <para>
    /// <b>为什么必须带状态。</b> 环境事实住在 <see cref="PlannerState"/> 里，无状态属性拿不到它们。
    /// 不带的话，同一内核上改写时间轴、敌人出现或消失，这个哈希一动不动，
    /// 于是 `PlanReplanReason.EnvironmentChanged` 只在"换了内核"时可达——
    /// 而换内核根本不是"环境变了"。
    /// </para>
    /// <para>
    /// 只折**可打性**（`IsTargetable`/`IsInvulnerable`）而不折血量：血量是状态内容，
    /// 已经由 `StateVersion` 那一位负责。折重了会让同一件事在两个分量上同时变化。
    /// </para>
    /// </summary>
    public ulong EnvironmentHashAt(in PlannerState state)
    {
        var hash = EnvironmentHash;

        hash = Fold(hash, (ulong)state.EnemyCount);

        // 时间轴折**内容**而不只是条数：把"伤害 @600"改成"击退 @600"条数不变、决策会变。
        // 这与 `PlannerState.ValueEquals`/`ComputeCheapKey` 的口径一致，那两处同样按逐格比较。
        hash = Fold(hash, (ulong)state.TimelineEventCount);
        for (var index = 0; index < state.TimelineEventCount; index++)
        {
            var scheduled = state.TimelineEvents[index];
            hash = Fold(hash, (ulong)scheduled.Kind);
            hash = Fold(hash, (ulong)scheduled.AtMs);
            hash = Fold(hash, (ulong)scheduled.EndMs);
            hash = Fold(hash, scheduled.Subject.ObjectId);
            hash = Fold(hash, (ulong)scheduled.Subject.LifecycleOrdinal);

            // **来源与置信度也进**：`ValueEquals` 把"观测到的窗口"与"推断出来的窗口"当成不同状态，
            // 而判定层只让可靠戳的窗口否决动作（估计窗口照常放行）。同一时刻、同一区间，
            // 观测 vs 估计一个是硬事实一个是猜测——折成同一个环境就是把猜测当成了证据。
            hash = Fold(hash, (ulong)scheduled.Stamp.Origin);
            hash = Fold(hash, (ulong)scheduled.Stamp.Confidence);
        }

        // 阶段今天没有生产写入点（`PlannerState.Phase` 的注释承认这一点），折它恒等于折 0。
        // 留着是因为契约把"阶段"算进环境：等真有写入点时，这里已经对了，不用再想一遍。
        hash = Fold(hash, (ulong)state.Phase);

        for (var index = 0; index < state.EnemyCount; index++)
        {
            var enemy = state.Enemies[index];
            hash = Fold(hash, enemy.Identity.ObjectId);

            // **生命周期序号必须一起折。** 契约（`PlanTargetId` 的文档）说得很清楚：
            // 同一个 `ObjectId` 会被游戏复用给重生后的敌人，身份是"对象 + 第几次生命周期"。
            // 只折 `ObjectId` 会把"旧身体"与"新身体"折成同一个环境——而旧身体身上的 DoT 快照
            // 与义务必须随重生作废，这正是这个序号存在的全部理由。
            // 时间轴主体那一支折了它，`ValueEquals` 与 `ComputeCheapKey` 也比了它；
            // 保持环境哈希口径一致。
            hash = Fold(hash, (ulong)enemy.Identity.LifecycleOrdinal);
            hash = Fold(hash, (ulong)(enemy.IsTargetable ? 1 : 0));
            hash = Fold(hash, (ulong)(enemy.IsInvulnerable ? 1 : 0));
        }

        return hash;
    }

    /// <summary>FNV-1a 逐字节折叠，供两份环境哈希共用。</summary>
    private static ulong Fold(ulong current, ulong value)
    {
        for (var shift = 0; shift < 64; shift += 8)
        {
            current ^= (value >> shift) & 0xFFUL;
            current *= 1099511628211UL;
        }

        return current;
    }


    /// <summary>
    /// 诗人的动作 id → 种类查询器。**这是这个接口唯一应该有的实现形状**：
    /// 内核持有动作表，所以它能准确回答；包/外层拿不到这张表，所以它们不能。
    ///
    /// <para>
    /// 它存在的用途只有一个：让 <see cref="PlanConstraintSet.DetectConflicts"/> 能比较
    /// "类别禁令"与"动作义务"的重叠。两者主体数值永不相等，只比数值必然漏检——
    /// 而漏检的后果是"爆发类别全禁 + 战斗之声义务"这种硬矛盾被静默放过。
    /// </para>
    /// </summary>
    public PlanActionKindResolver ActionKinds => ResolveActionKind;

    // 查不到返回 null（不是猜一个默认值）：猜会把不相干的两条约束报成冲突，
    // 而假冲突会把可行方案说成不可行，比漏检更糟。
    /// <summary>
    /// 诗人的风险预算：**只用状态里已有的读数**，不引第二份投影。
    ///
    /// <para>
    /// 判据刻意保守到"只报确定会死"：HP 为 0 才是 <see cref="PlanRiskVerdict.Dies"/>；
    /// 其余情况一律返回 <see cref="PlanRiskBudget.Unknown"/>，因为"即将到来的伤害"与
    /// "可获得的治疗"这两份投影不在 <see cref="PlannerState"/> 里——
    /// 猜一个会把"暂时不知道"报成"会死"，而假不可行会毙掉本来可行的方案。
    /// </para>
    /// <para>
    /// 这就够了：这个接口存在的意义是让"内核能报风险"这件事**可达**，
    /// 而不是让内核在没有投影的情况下编一份投影。等伤害/治疗投影接上之后才谈得上更细的判定。
    /// </para>
    /// </summary>
    public PlanRiskBudget RiskBudget(in PlannerState state)
    {
        // HP 为 0 ⇒ 最好情况也活不下来（剩余血量必然 ≤ 0）。这是**确定**的。
        if (state.Hp == 0)
        {
            return PlanRiskBudget.Create(
                hp: 0,
                incomingDamage: 1,
                declaredHealing: 0,
                envelope: 0);
        }

        return PlanRiskBudget.Unknown;
    }

    /// <summary>
    /// 诗人内核的状态覆盖查询：查动作事实表的 `AppliedStatuses`。
    ///
    /// <para>
    /// 这是 `EffectObligation` 能判的前提。没有它，规划层的联合检查只能对
    /// "某效果必须在窗口内持续有效"这类义务返回 `Indeterminate`，整项检查作废。
    /// </para>
    /// </summary>
    public bool AppliesStatus(in PlanAction action, int statusId)
    {
        if (BardActionTable.Find(action.ActionId) is not { } spec)
            return false;
        foreach (var applied in spec.AppliedStatuses)
        {
            if (applied.StatusId == (uint)statusId)
                return true;
        }

        return false;
    }

    private static PlanActionKind? ResolveActionKind(int actionId) =>
        BardActionTable.Find(actionId) is { } spec ? spec.Kind : null;

    /// <summary>
    /// 给起点状态填一个**可攻击的敌人**。
    ///
    /// <para>
    /// `CreateStart` 不建敌人 ⇒ `EnemyCount = 0` ⇒ 需要目标的那半域
    /// （两条 DoT、辉煌箭、九天连箭……）在真实证据里**一次都不会出现**。
    /// 实测：30 秒轨迹 12 步、**0 个带目标动作**，而"完整可行轨迹"这个词撑不住
    /// 一半域从未被触及。
    /// </para>
    /// <para>
    /// 这个入口不改变 `CreateStart` 的既有形状（既有调用方逐位不变），
    /// 只给"要在真实域上做教师"的调用方一个显式的、可解释的起点。
    /// </para>
    /// <para>
    /// `Stamp` 用 <see cref="PlanFactStamp.Observed"/>：`IsActionable` 要求可靠戳
    /// （`Measured`/`Exact`），而"我刚把它放进去"是**确定**的事实，不是估计。
    /// 用 `Estimated` 会让这个敌人不可攻击，于是这整件事白做。
    /// </para>
    /// </summary>
    public static void AddTarget(ref PlannerState state, PlanTargetId identity, uint hp = 1_000_000, uint maxHp = 1_000_000)
    {
        if (state.EnemyCount >= PlanCapacity.Enemies)
            throw new InvalidOperationException(
                $"PlanCapacity.Enemies is {PlanCapacity.Enemies}; a teacher fixture must not silently drop targets.");

        state.Enemies[state.EnemyCount++] = new PlanEnemySlot
        {
            Identity = identity,
            Hp = hp,
            MaxHp = maxHp,
            HasKnownHp = true,
            IsTargetable = true,
            IsInvulnerable = false,
            Stamp = PlanFactStamp.Observed
        };
    }

    /// <summary>造一个起点状态：时间 0、GCD 就绪、没在唱歌、时间按事实表的歌时长。</summary>
    public PlannerState CreateStart()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = GeneratedFacts.GcdSlotMs;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.Mp = 10_000;
        // 起点状态取内核视界作为战斗终点（适用于夹具/求解器环境，保证 TerminalValue 可求值；生产环境走 EmptyUnknown 为 UnknownMs）。
        state.CombatEndMs = _horizonMs;
        // 起点状态**当场带上模型版本**：不是等调用方记得补一次 `WithModelHash`。
        // 缓存键的第四个分量从第一帧起就非 0，于是"模型换了"这件事在缓存层立刻可见。
        state.Versions = PlanStateVersions.Initial.WithModelHash(BardModelHash.Current);


        // 量谱初值全部写成"已知的 0"：没在唱歌、没诗心、没灵魂之声、没有加护。
        // 这不是"未知"——战斗开始时这些量确实是 0。把它们留成未知会让所有依赖量谱的动作
        // 一律判不合法，搜索域直接空掉。
        SetKnown(ref state, PlanGaugeField.ActiveSong, 0);
        SetKnown(ref state, PlanGaugeField.SongRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.Repertoire, 0);
        SetKnown(ref state, PlanGaugeField.SoulVoice, 0);
        SetKnown(ref state, PlanGaugeField.MuseStacks, 0);
        SetKnown(ref state, PlanGaugeField.MuseRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.EthosStacks, 0);
        SetKnown(ref state, PlanGaugeField.EthosRemainingMs, 0);
        SetKnown(ref state, PlanGaugeField.CodaMage, 0);
        SetKnown(ref state, PlanGaugeField.CodaArmy, 0);
        SetKnown(ref state, PlanGaugeField.CodaWanderer, 0);

        // 4/5 节拍的全局相位从 0 起算（世界侧 `BardGaugeModel._procTicks` 同样从 0 起）。
        SetKnown(ref state, PlanGaugeField.GlobalProcTicks, 0);

        BuildRecastGroups(ref state, charged: true);

        return state;
    }

    /// <summary>
    /// **显式"什么都不知道"的起点**：每个字段都留未知，一个都不猜。
    ///
    /// <para>
    /// 规则是"**不得从 `CreateStart()` 带出满 CD、满资源、预设歌或完整状态时长**；
    /// 可定义显式 `EmptyUnknown` 构造"。<see cref="CreateStart"/> 是**训练/教师夹具的起点**——
    /// 它的满层满资源是一个被声明的假设（"这场战斗从头开始，玩家什么都有"），
    /// 对离线标签完全正确；但对**生产投影**它是错的：真实帧里玩家可能正在冷却、
    /// 正在读条、身上有别人给的 buff。把夹具的假设当观测，等于凭空造出一次可用的大招。
    /// </para>
    /// <para>
    /// 与 <see cref="CreateStart"/> 的逐项差别：
    /// </para>
    /// <list type="bullet">
    /// <item><description>量谱**一个槽都不写**（`GaugeSlotCount = 0`）。`CreateStart` 写 11 个
    /// "已知的 0" 是因为"战斗刚开始时这些确实是 0"；投影不知道战斗走到了第几秒，
    /// 所以连"没在唱歌"都不能断言。`TryGetGauge` 返回 false 与"值是 0"是两件事，
    /// 依赖量谱的前提因此判不合法——那正是这条规则要的"决定合法性的未知 ⇒ 不提交"。</description></item>
    /// <item><description>复唱组**层数是 0 且戳未知**。`PlanRecastSlot.Charges` 是裸
    /// <c>byte</c>、没有"未知"编码，所以"不知道还有几层"只能编码成 0——后果是那条动作
    /// 不合法。这不是缺陷：手里不知道有没有层时按出去，比少按一次糟得多。</description></item>
    /// <item><description>`CombatEndMs` 是 <see cref="PlannerClock.UnknownMs"/>。**视界不是战斗终点**：
    /// "不知道战斗何时结束就编码为 unknown，不能设成 `h`"。
    /// `CreateStart` 写 `_horizonMs` 有它自己的理由（见那里的长注释：让同一内核上的
    /// `PlanOracle` 能打分），那条理由只对夹具成立。</description></item>
    /// <item><description>`Hp`/`MaxHp`/`Mp` 全是 0：观测层可能给不出血量，给不出时不能写成满血。</description></item>
    /// </list>
    /// <para>
    /// **它不保证产出可用的状态。** 一个什么都没填的 `EmptyUnknown` 状态里没有任何合法动作
    /// ——这是设计意图，不是遗漏。投影的职责是把它能读到的字段填进去，读不到的留在这里，
    /// 并**记下缺口**（见 `BardStateProjector.ProjectionGaps`）。
    /// </para>
    /// </summary>
    public PlannerState EmptyUnknown()
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdRemainingMs = 0;
        state.GcdDurationMs = GeneratedFacts.GcdSlotMs;
        state.CombatEndMs = PlannerClock.UnknownMs;
        state.Versions = PlanStateVersions.Initial.WithModelHash(BardModelHash.Current);

        BuildRecastGroups(ref state, charged: false);

        return state;
    }

    /// <summary>
    /// 按事实表把复唱组建出来。
    ///
    /// <para>
    /// **容量不够时必须抛，不能 break。** 少写一个组等于那条动作在推演里没有冷却——
    /// 它可以被连打，而状态、收益、事件三类断言全都不会红（症状与"机制算错"同级，
    /// 且事后极难归因）。`PlanCapacity.RecastGroups` 是按事实表的组键数定的，
    /// 走到这个分支只可能是"事实表新增了组键而容量没跟上"，那是一个必须当场暴露的配置错误。
    /// </para>
    /// <para>
    /// <paramref name="charged"/> 只为两个起点服务：<c>true</c> = 夹具假设"满层可用"；
    /// <c>false</c> = 投影的"不知道有没有层"。**上限与单层时长两个数在两种起点下都一样**——
    /// 它们是模型常数（事实表声明的），不是观测；只有"现在还有几层"才是观测。
    /// </para>
    /// </summary>
    private static void BuildRecastGroups(ref PlannerState state, bool charged)
    {
        var seen = new List<int>();
        foreach (var spec in BardActionTable.Actions)
        {
            var groupKey = BardActionTable.GroupKeyOf(spec);
            if (seen.Contains(groupKey))
                continue;
            seen.Add(groupKey);
            if (state.RecastGroupCount >= PlanCapacity.RecastGroups)
            {
                throw new InvalidOperationException(
                    $"PlanCapacity.RecastGroups is {PlanCapacity.RecastGroups} but the facts table declares "
                    + $"at least {seen.Count} distinct recast group keys; the state would silently lose cooldowns.");
            }

            var index = state.RecastGroupCount++;
            state.RecastGroups[index] = new PlanRecastSlot
            {
                GroupKey = groupKey,
                Charges = charged ? (byte)Math.Max(1, spec.Charges) : (byte)0,
                MaxCharges = (byte)Math.Max(1, spec.Charges),
                PerChargeMs = spec.RecastMs,
                NextChargeAtMs = PlannerClock.UnknownMs,
                Stamp = charged ? PlanFactStamp.Applied : PlanFactStamp.Unknown
            };
        }
    }

    private static void SetKnown(ref PlannerState state, PlanGaugeField field, int value) =>
        state.SetGauge(field, value, PlannerClock.UnknownMs, PlanFactStamp.Applied);

    /// <inheritdoc />
    public bool IsLegal(in PlannerState state, in PlanAction action, out string? reason)
    {
        // 终止状态没有任何合法动作（与 IsTerminal 统一判据）。
        if (IsTerminal(state, _horizonMs))
        {
            reason = "the state is terminal, so no action is legal";
            return false;
        }

        // 约束集先判：硬禁令是外部意图，机制层没有资格放行。
        if (_constraints is { } constraints &&
            constraints.IsProhibited(state.NowMs, action.ActionId, action.Kind, action.Target.Enemy))
        {
            reason = "prohibited by a hard constraint";
            return false;
        }

        if (action.IsWait)
        {
            if (action.WaitUntilMs <= state.NowMs)
            {
                reason = "wait must move forward in time";
                return false;
            }

            if (action.WaitUntilMs > _horizonMs)
            {
                reason = "wait must not pass the horizon";
                return false;
            }

            // 等待占的是整段区间，不是一瞬间：点查询会漏掉"在锁开始前发起、整段跨过锁"的情形。
            if (_constraints is { } overConstraints &&
                overConstraints.IsProhibitedOver(state.NowMs, action.WaitUntilMs, action.ActionId, action.Kind, action.Target.Enemy))
            {
                reason = "wait spans a hard action lock";
                return false;
            }

            // **时间轴上的锁行动窗口，对等待同样是区间判定。**
            //
            // 与上面那条约束同一个理由：等待要么整段落在锁之外，要么就不合法。只判发起时刻
            // 会让"在锁开始前一毫秒发起、一直等到锁结束之后"这一手在实现上合法，
            // 而那正是这条判据想禁止的形状（锁住的是"能不能做决定"）。
            //
            // 端点口径与 `IsProhibitedOver` 一致：等待覆盖 (NowMs, WaitUntilMs]，锁覆盖 [StartMs, EndMs)，
            // 因此"刚好等到锁开始那一毫秒"合法（两段相接不相交），"落到锁中间"与"跨过锁末"都不合法。
            if (SpansDeclaredActionLock(state, state.NowMs, action.WaitUntilMs))
            {
                reason = "wait spans a declared action-lock window";
                return false;
            }

            reason = null;
            return true;
        }

        var spec = BardActionTable.Find(action.ActionId);
        if (spec is null)
        {
            reason = "unknown action";
            return false;
        }

        if (spec.IsGcd && !state.IsGcdReady)
        {
            // `IsGcdReady` 对"剩余未知"也返回 false（见 `GcdRemainingUnknown`），
            // 于是这里必须把两种原因分开说：GCD 真的在转，与"读不到还剩多少"。
            reason = state.GcdRemainingUnknown
                ? "the GCD remainder is unknown, so a GCD cannot be committed"
                : "the GCD slot is still running";
            return false;
        }

        // 织入容量：**宿主的读数进状态之后，这里才判得对。**
        //
        // 把这条判据写进 `IsLegal` 会让内核与世界分叉（GCD 就绪时游戏里
        // oGCD 随时可用），写成候选域的过滤又会让第一发之前（GCD 也是"就绪且在跑"）连
        // 起手都做不了。真正的缺口是**内核不知道宿主这一格接不接得住**，于是它把一发
        // 交不出去的能力技忠实地排成首步，两条 lane 互让、整格空转（实测复活后 10 秒零动作）。
        //
        // 容量是状态里的一个读数（`WeaveSlotsAvailable` + `WeaveCapacityKnown`）：
        // 内核照常认为"能做"，只是把它排到下一格；`WeaveCapacityKnown == false`（夹具、
        // 教师、离线标签）时这条门完全不参与，判定与无容量读数时一致。
        if (!spec.IsGcd && state.WeaveCapacityKnown && state.WeaveSlotsAvailable <= 0)
        {
            reason = "the host has no weave slot open this frame";
            return false;
        }

        // 动画锁挡**所有**动作，GCD 也挡。世界侧 `IsReady` 对三种 kind 一视同仁地要求
        // `_animationLockMs <= 0`，而 `UseAction` 给每一发（GCD 与 oGCD 一样）都抬高它——
        // 只给 oGCD 记账会让内核认为"GCD 之后可以立刻接一发 oGCD（甚至立刻下一发 GCD）"。
        if (state.AnimationLockUnknown)
        {
            // 剩余未知时**不许**当成"没有动画锁"：`UnknownMs` 是 `long.MinValue`，
            // 裸比 `> 0` 会得到 false，于是每一发都被放行——比读错一个数更糟。
            reason = "the animation lock remainder is unknown, so no action can be committed";
            return false;
        }

        if (state.AnimationLockRemainingMs > 0)
        {
            reason = "the animation lock is still running";
            return false;
        }

        // **时间轴：按生效时刻判，不按发起时刻判。**
        //
        // 这与"可提交时刻 ≠ 生效时刻"是同一件事的另一面：GCD 有 500 ms 提前排队窗，
        // 一发在 t 提交的 GCD 在 t+500 才生效。用发起时刻去判"会不会落在升空里"，
        // 判的其实是上一格，误差正好一整格——而且在读数上完全看不出来（动作合法、也真的放出去了）。
        // `EffectiveInstantOf` 是 `ApplyAction` 结算复唱与跳伤用的同一个算式，这里复用它是刻意的：
        // 合法性说的"生效"必须与转移说的"生效"是同一个时刻，否则两者会在边界上互相打架。
        var effectiveMs = EffectiveInstantOf(state.NowMs, spec);

        // **预拉：提前出手不能把战斗拉起来。**
        //
        // 倒计时期间有一类动作可以在开怪前落地而**不造成伤害**：自身 buff（猛者/战斗之声/光明神/
        // 纷乱箭/放浪神）、爆发药、位移。它们的落地时刻早于开怪完全没有副作用——真机上爆发药可以
        // 提前几秒喝，增益类技能也可以在开怪前就挂上。另一类动作会立刻命中目标（GCD 武器技能、
        // 直接伤害的能力技），它们一旦在开怪前生效就把 Boss 拉起来了。
        //
        // 所以这条门按**落地时刻**判，而不是按动作 id 判：
        //
        //   落地时刻 = 生效时刻 + `PrePullLandingDelayMs`
        //            = （现在 + 读条）+ 按下到伤害生效的那段延迟
        //
        // 判据只有一条：**会命中目标的动作，伤害不许在"开怪前还剩 `PrePullLandingGuardMs` 之前"
        // 落地**。于是"提前多少毫秒可以按下"是**算出来的**：读条 0 的瞬发 GCD 在剩 1 500 ms 时
        // 按下 ⇒ 落地落在剩 300 ms 处，恰好踩线；剩 1 600 ms 时按下就超了。
        //
        // **为什么不做成"哪些 id 可以预拉"的名单**：名单是死数据，发一个新技能就要改一处，
        // 而且它表达不了"同一发在还剩 2 秒时能拉、还剩 5 秒时不能拉"。判据要的是**时刻**。
        //
        // **不命中目标的动作不受这条门约束**：自身 buff 与爆发药在开怪前生效本来就没有副作用，
        // 能提前多久由复唱/量谱/药水冷却决定。
        if (state.InCountdown)
        {
            var pullAtMs = state.PullAtMs;
            if (PlannerClock.IsKnown(pullAtMs))
            {
                var hitsTarget = spec.Potency > 0f || BardActionTable.RequiresHostileTarget(spec);
                if (hitsTarget)
                {
                    var landingMs = effectiveMs + PrePullLandingDelayMs;
                    var earliestAllowedMs = pullAtMs - PrePullLandingGuardMs;
                    if (landingMs < earliestAllowedMs)
                    {
                        reason = "this action would land at "
                            + landingMs
                            + " ms, "
                            + (earliestAllowedMs - landingMs)
                            + " ms before the pre-pull line of "
                            + earliestAllowedMs
                            + " ms (the pull is at "
                            + pullAtMs
                            + " ms)";
                        return false;
                    }
                }
            }
        }

        if (state.IsInsideDeclaredActionLockWindow(effectiveMs))
        {
            reason = "the action lands inside a known action-lock window";
            return false;
        }

        // 目标形状：声明了"挂到目标身上"的动作必须指向一个**此刻可行的敌人**；
        // 其余动作不接受敌对目标（把治疗/自身 buff 指到敌人身上是另一个动作，不是这一发）。
        var requiresHostile = BardActionTable.RequiresHostileTarget(spec);
        if (requiresHostile != action.Target.IsEnemy)
        {
            reason = requiresHostile
                ? "this action must be aimed at a hostile target"
                : "this action does not take a hostile target";
            return false;
        }

        if (requiresHostile)
        {
            var enemyIndex = state.IndexOfEnemy(action.Target.Enemy);
            if (enemyIndex < 0)
            {
                reason = "the target is not in the enemy table";
                return false;
            }

            if (!state.Enemies[enemyIndex].IsActionable)
            {
                reason = "the target is not actionable (untargetable, invulnerable, or its facts are unreliable)";
                return false;
            }

            // 已声明的可攻击区间比槽位读数更窄时，以区间为准。
            //
            // **不判这一条会怎样**：时间轴宣布"这一分钟里它能被打"或"这两个 GCD 里它打不了"，
            // 但搜索照打不误——区间被报进事件表（推进路径会停在那里），却没有任何一条判定用它。
            // 那正是"填了但没人读"换了个位置重现：读数上事件确实被识别了，决策上完全不存在。
            //
            // 只否决不落在**任何**相关已声明区间里的时刻；`null`（时间轴什么都没说）时照原样放行，
            // 因为把"没声明"当成"不可攻击"会让所有没有时间轴的状态变成零合法动作。
            //
            // **必须把目标一起传进去**：开场两只敌人时"A 现在无敌"与"B 现在能打"可以同时成立，
            // 只按时刻判会让给 A 声明的窗口把打 B 的动作也挡掉（多挡比少挡更难发现）。
            //
            // 判的是**生效时刻**（`effectiveMs`），与上面锁行动窗、与 `ApplyAction` 的结算时刻同一个口径。
            if (state.IsInsideDeclaredTargetableWindow(effectiveMs, action.Target.Enemy) == false)
            {
                reason = "a declared targetable window says this instant cannot be attacked";
                return false;
            }

            // **时间轴宣布的不可选中区间，按生效时刻否决。**
            //
            // 与上面那条是互补的两种声明：那条说"什么时候行"，这条说"什么时候不行"。
            // 少了这一条会怎样：`BardObservation` 只把时间轴的 `despawnMs` 与 DoT 黑名单读进去，
            // 窗口只影响"窗起点怎么选"，**不影响合法性**——于是"20 秒后升空 8 秒"这条声明
            // 在搜索里完全不存在，爆发照样压在窗里，读数上一切正常。
            //
            // 与槽位读数（`Enemies[i].IsActionable`）的关系：那一刻的真实可选中性只能由**当前帧**
            // 回答，将来还没有发生。所以两者都必须有：槽位管"现在能不能打"，这条管"这一发落地时能不能打"。
            if (state.IsInsideDeclaredUntargetableWindow(effectiveMs, action.Target.Enemy))
            {
                reason = "the action lands inside a known untargetable window";
                return false;
            }

            // 射程：动作自带的射程是事实表的值；敌人距离未知时**不判**（不知道就不要据此拒绝，
            // 但也不要把"未知"当成"在射程内"——所以只在这条判定上放过，其余硬判据照旧）。
            var distance = state.Enemies[enemyIndex].DistanceMilliYalms;
            if (distance >= 0 && spec.RangeYalms > 0f && distance > spec.RangeYalms * 1_000f)
            {
                reason = $"the target is out of range ({distance / 1_000f} yalms > {spec.RangeYalms} yalms)";
                return false;
            }

            // **DoT 要跳得完才铺。**
            //
            // 一条 DoT 的价值全在跳数上，而跳数被"目标还能在场多久"截断：给一个 3 秒后消失的
            // 目标铺 45 秒 DoT，一条也跳不出来，可是估值只按 `ExpiresAtMs` 算满跳
            // （`BardRewardModel.PassiveValueOver` 不知道目标会先走），于是它会**优先**挑这个目标
            // ——越是要死的目标越"便宜地"拿到一条满额收益。这不是策略口味问题：把收益算对的前提
            // 是"这条 DoT 真的会跳"，而那个前提由寿命决定，所以判据属于合法性。
            //
            // 门槛 4 跳（12 秒）取的是现有搜索侧对烈毒咬箭的下限（`RequiredDotTicks`），
            // 也就是两条 DoT 里**更宽**的那一档：它只会否掉明显跳不完的情形，不会替估值
            // 决定"这一发值不值得"。
            //
            // 寿命未知（-1）时放行：不知道就交给估值，不据此拒绝（与距离未知时不判射程同口径）。
            if (BardActionTable.IsDotAction(spec))
            {
                var ticks = state.Enemies[enemyIndex].DotTicksWithin(GeneratedFacts.DotDurationMs, GeneratedFacts.DotTickMs);
                if (ticks < MinimumDotTicks)
                {
                    reason = $"the target will only live {ticks} dot ticks, below the {MinimumDotTicks}-tick floor";
                    return false;
                }
            }
        }

        // 复唱组：至少一层可用。
        var groupKey = BardActionTable.GroupKeyOf(spec);
        var groupIndex = state.IndexOfRecastGroup(groupKey);
        if (groupIndex >= 0 && state.RecastGroups[groupIndex].Charges == 0)
        {
            reason = "no charge left in the recast group";
            return false;
        }

        // 量谱前提。读不到的量按不合法处理（未知不可当成满足）。
        foreach (var condition in spec.Preconditions)
        {
            if (!BardMechanics.Satisfies(state, condition))
            {
                reason = $"gauge precondition '{condition.Kind}' is not satisfied";
                return false;
            }
        }

        reason = null;
        return true;
    }

    /// <inheritdoc />
    public int CandidateActions(in PlannerState state, Span<PlanAction> destination, out bool truncated)
    {
        // 终止状态没有任何合法延续，直接委托 IsTerminal 统一判据。
        if (IsTerminal(state, _horizonMs))
        {
            truncated = false;
            return 0;
        }

        // 义务已经错过 ⇒ 这一刻起没有任何合法延续，返回 0 让搜索记成死路。
        if (state.MissedObligationCount > 0)
        {
            truncated = false;
            return 0;
        }
        var written = 0;
        var total = 0;

        // **归属门**（G14）：规划器不该主动挑"玩家按住的那一发"。
        //
        // `PlanOwnershipGate.IsSelfSelectable` 的判据是"只有 `Automatic` 可自选"，
        // 而它此前**零调用点**——于是三档归属在行为上只有一档。这条把它接进候选收集：
        // 玩家按住的动作**不进候选**，玩家自己会打，规划器再挑一次等于把同一发算两次。
        //
        // **但它仍然是可行性证据**：`IsLegal` 照样问"是否被禁"，所以
        // "因为玩家按住了这一发、那个窗口里排不下"依然会出现在证据里。
        // 把这两件事压成一个"要不要忽略这条约束"的布尔，会让"不该选"与"不算数"
        // 两种完全不同的情形同形——而那正是 `PlanOwnershipGate` 文档里明写禁止的。
        var ownershipConstraints = _constraints;

        // 敌对目标的候选：**每个可行的敌人各一发**。没有可用敌人时，需要目标的动作整类缺席——
        // 那是真实的域收缩（打不到就是打不到），不是截断，所以不置 `truncated`。
        Span<PlanTargetId> targets = stackalloc PlanTargetId[PlanCapacity.Enemies];
        var targetCount = 0;
        for (var index = 0; index < state.EnemyCount; index++)
        {
            if (state.Enemies[index].IsActionable)
                targets[targetCount++] = state.Enemies[index].Identity;
        }

        foreach (var spec in BardActionTable.Actions)
        {
            // **被替换掉的低级形态不进候选域。**
            //
            // 事实表里 `97 heavy-shot` 与 `16495 burst-shot` 是**同一个槽位的两种形态**：
            // 76 级以后前者再也不存在。内核没有等级概念，于是它把两者都当候选，
            // 而搜索更喜欢 97（160 威力、同样是"零成本 GCD"，在搜索眼里和 16495 一样能占格），
            // 方案便以 `97` 开头。桥要把它交给宿主时，包的动作目录里根本没有这个 id
            // （`BardActions.TryFindByCanonicalId` 只认 16495），于是 `LastIntentRejectReason`
            // 停在 `unknown-action`，**方案签得出来但一发也交不出去**。
            // 症状：`PlansAdopted > 0`、`SubmissionHandedOut == 0`、GCD 全程没有可用的提交。
            if (BardActionTable.IsSuperseded(spec.ActionId))
                continue;

            // **oGCD 不因"GCD 已就绪"被排除，这里也不判。**
            //
            // 我先后把这个条件试过两个位置，都错了：
            //   * 放进 `IsLegal` ⇒ 内核说"非法"、世界说"合法"，`BardWorldParityTests` 在歌 116 上
            //     当场分叉，28 条红；
            //   * 放进这里（候选域）⇒ `CandidateDomainCoversEveryActionKind` 看不到 `Ogcd`，
            //     20 条红——而且**语义上就错**：开场第一发之前 GCD 就是"就绪且周期在跑"，
            //     真实玩法里那时照样放爆发药与猛者/战斗之声，把它们排除掉连起手都做不了。
            //
            // 真正的缺陷不在"该不该考虑 oGCD"，而在**宿主把这一刻的容量算成了 0**：
            // `weavesThatFit` 的分子 `GcdRemainingMs - 锁 - 延迟 - 余量` 在 `GcdRemainingMs == 0`
            // 时必然为负，于是"GCD 已转好、还没交下一发"这个瞬间任何 oGCD 都被拒。
            // 那是装配的窗口算术，修在 `CombatScheduler.CalculateWindow`（见那里的 `standaloneOgcd`）。

            // **开关层**（用户 2026-11-03 第 ① 条）：窗外不交爆发开关。
            //
            // 用户的原话（术语按国服写）："在不进入爆发时，对于诗人来说，放浪神/双 buff/猛者/纷乱等技能是不会使用的，
            // 这应该是一个天然的剪枝策略"。这句话在搜索里成立的理由不是"省时间"，而是
            // **窗外交出去的那几个乘区状态没有任何东西可乘**：猛者/战斗之声/光明神的全部价值
            // 都在窗内的后续 GCD 上，纷乱箭的价值在下一发辉煌箭。窗外交 = 纯损失一次复唱。
            //
            // 判据只放在**候选域**、不放进 `IsLegal`：窗外的开关完全合法（玩家手按照样打得出），
            // 只是不该由规划器挑。这与归属门 G14 是同一条理由。
            //
            // `BurstWindowKnown == false` 时这一条**完全不参与**——教师、内核测试、离线标签
            // 都不填它，默认必须等于"窗开着"，否则那些路径一夜之间失去所有爆发开关。
            if (_pruneCandidateDomain && state.BurstWindowKnown && !state.InBurstWindow && BardBurstSwitches.IsSwitch(in spec))
                continue;

            // **锚序门**：非锚的开关只在锚已经挂着时才进候选域。
            //
            // 与上面的窗外门、下面的续期门同一条理由：它们都**合法**，只是不该由规划器挑。
            // 实测（2026-11-05，lindwurm `eval kpi --opener=none`）：光明神的最终乐章在
            // 122700 就开了，猛者到 124600 才开，于是第 2 个窗 `[129700..142700)` 只有
            // 13 秒 / 5 个 GCD——三条 20 秒 buff 的交集被"先开的那条"白烧掉了一段。
            // 把非锚开关压到锚之后再进候选，`own-buff-align-share` 0.738806 → 1.0、
            // `burst-window-actions` 18 → 19（窗更短但每窗补的项更少），
            // 全局回归条数 11 → 10。
            if (_pruneCandidateDomain && state.BurstWindowKnown && !BardBurstAnchor.MayOffer(in state, in spec))
                continue;

            // **资源门**（P4 补）：绝峰箭在灵魂之声够不到"打完给预备"那条线时不进候选域。
            //
            // 同样只放候选域：门槛之下这一发完全合法，只是不该由规划器挑。
            // 实测（2026-11-05，lindwurm）10 发绝峰箭全在灵魂之声 < 80 时交出，
            // 而爆破箭（那份预备的唯一出口）一发都没有；整条禁掉后
            // `objective 89447 → 89869`、`potency 67620 → 68050`。
            // 门槛值从事实表里那条施加条件读，不写死。
            if (_pruneCandidateDomain && !BardApexGate.ShouldOffer(in state, in spec))
                continue;

            // **切歌门**（G1）：歌没到该切的时刻、或者切的不是周期里的下一首 ⇒ 不进候选域。
            //
            // 与上面三条同一条理由：不到点的换歌**合法**，只是不该由规划器挑。
            // 实测（2026-11-05，lindwurm）歌轴完全不听周期——贤者唱 25 秒就切、放浪神只唱 15.6 秒，
            // 军神从 51.3 秒唱到自然到期 96.3 秒，而贤者要到 130.7 秒才转好，中间 34.4 秒没有歌。
            // 换歌在搜索眼里是"立刻拿到新歌的诗心/加速"，代价是"旧歌剩下的那几跳"，
            // 而那几跳落在截断视界之外——与续期门的"续一次像是白赚几跳"是同一个账面错觉。
            if (_pruneCandidateDomain && !BardSongCutGate.ShouldOffer(in state, in spec))
                continue;

            // **完美音调层数门**（G2）：诗心没攒满、又还来得及再攒一层 ⇒ 不进候选域。
            //
            // 完美音调吃掉全部诗心，威力分档 100 / 220 / 360（1 / 2 / 3 层）。2 层就交等于
            // 白送"再等一拍就多 140 威力"的那一拍。实测（2026-11-05，lindwurm）
            // 6 发里 5 发落在 2 层以下，KPI `resource-waste` 记 `pitchPerfectLowRepertoire=11`。
            if (_pruneCandidateDomain && !BardPitchPerfectGate.ShouldOffer(in state, in spec))
                continue;

            // **碎心箭留存门**（G4）：军神期间、充能没满、下一轮放浪神窗落得进视界 ⇒ 不进候选域。
            //
            // 碎心箭与死亡箭雨共用 3 层充能（15 秒一层），是唯一"有伤害、但打进爆发窗更值"的存量。
            // 实测（2026-11-05，lindwurm）军神期 93.8 / 109.0 / 123.8 秒各交一发，切到放浪神时
            // 手上是空的；用户第 4 条要求"军神期间留一些，切回放浪神爆发时打进去"。
            // 满层就交（复唱满层停走，攒着等于少打），窗口比一层复唱还近时才破例攒着。
            if (_pruneCandidateDomain && !BardHeartbreakGate.ShouldOffer(in state, in spec))
                continue;

            if (BardActionTable.RequiresHostileTarget(spec))
            {
                for (var index = 0; index < targetCount; index++)
                {
                    var aimed = PlanAction.Of(spec.ActionId, spec.Kind, PlanTarget.EnemyOf(targets[index]));
                    if (!IsLegal(state, aimed, out _))
                        continue;

                    // **续期门**：只续期的动作在"不值得续"的时候不进候选域。
                    //
                    // 与下面的爆发开关、上面的归属门同一条理由：它**合法**（玩家手按照样打得出），
                    // 只是不该由规划器挑。实测（2026-11-05）150 s 的 lindwurm 里 21 次
                    // 伶牙俐齿全在剩余 17–35 秒时续；把它整条禁掉之后同一场
                    // `objective 86619 → 87270`、`direct 59845 → 60585`，而 `dot` 一位都没变——
                    // 那些续期换来的跳伤恰好是零，只花掉了 GCD。
                    if (_pruneCandidateDomain && !BardDotRefreshGate.ShouldOffer(in state, spec, targets[index]))
                        continue;

                    if (ownershipConstraints is { } aimedOwners && aimedOwners.IsHeldByPlayerOrExternal(
                        state.NowMs, aimed.ActionId, aimed.Kind, aimed.Target.Enemy))
                    {
                        // 归属门（G14）：玩家/外部按住的那一发不进候选——
                        // 玩家自己会打，规划器再挑一次等于把同一发算两次。
                        // 它**仍然合法**（`IsLegal` 已放行），所以冲突时照样是可行性证据。
                        continue;
                    }

                    total++;
                    if (written < destination.Length)
                        destination[written++] = aimed;
                }

                continue;
            }

            var action = PlanAction.Of(spec.ActionId, spec.Kind, PlanTarget.Self);
            if (!IsLegal(state, action, out _))
                continue;

            if (ownershipConstraints is { } selfOwners && selfOwners.IsHeldByPlayerOrExternal(
                state.NowMs, action.ActionId, action.Kind, action.Target.Enemy))
            {
                // 归属门（G14）：玩家/外部按住的那一发不进候选——
                // 玩家自己会打，规划器再挑一次等于把同一发算两次。
                // 它**仍然合法**（`IsLegal` 已放行），所以冲突时照样是可行性证据。
                continue;
            }

            total++;
            if (written < destination.Length)
                destination[written++] = action;
        }

        // 等待也是一等动作：等到下一个 GCD 就绪。
        //
        // **剩余未知时不能编一个"GCD 什么时候好"**：`NextGcdAtMs` 在未知时返回 `UnknownMs`，
        // 直接比较会掉进下面的兜底分支，等于凭空宣布"再等一个动画锁就好了"。未知时改成
        // "按最保守的整轮 GCD 时长等一次"——那是这个模型允许的最短合法等待，而且它会
        // 在真实读数出现后被下一帧的重规划替换掉。
        var gcdReadyAt = state.GcdRemainingUnknown
            ? state.NowMs + Math.Max(_animationLockMs, state.GcdDurationMs)
            : state.NextGcdAtMs;
        var waitAt = gcdReadyAt > state.NowMs ? gcdReadyAt : state.NowMs + _animationLockMs;
        var wait = PlanAction.Wait(waitAt);
        if (wait.WaitUntilMs <= _horizonMs && IsLegal(state, wait, out _))
        {
            total++;
            if (written < destination.Length)
                destination[written++] = wait;
        }

        // **"写满了"与"域正好这么大"必须可分辨**：不报告截断就是让一次缩水的搜索自称穷举。
        truncated = total > destination.Length;
        return written;
    }

    /// <inheritdoc />
    public bool Apply(in PlannerState state, in PlanAction action, out PlannerState nextState, out long effectiveAtMs)
    {
        // 这条路径没有世界裁决可拿，于是走求积（见 `PlanRandomPolicy`）：`Apply` 是"这条候选值多少"
        // 的口径，不是"这条轨迹到底发生了什么"。**但结算规则只有一份**——它转调的就是
        // `ApplyCore`，与 `ApplyAction` 逐字节同一套机制。
        var emitter = new PlanEventEmitter(
            sink: null,
            epoch: 0,
            PlanRandomPolicy.Quadrature,
            PlanRandomOutcome.None);

        return ApplyCore(state, action, ref emitter, out nextState, out effectiveAtMs);
    }

    /// <summary>
    /// 动作结算的**唯一实现处**：`Apply`（求积、无事件）与 `ApplyAction`（可裁决、可发事件）
    /// 都走这里。两份机制的分叉不会有任何断言看得见，所以只留一份。
    /// </summary>
    private bool ApplyCore(
        in PlannerState state,
        in PlanAction action,
        ref PlanEventEmitter emitter,
        out PlannerState nextState,
        out long effectiveAtMs)
    {
        nextState = state;
        effectiveAtMs = state.NowMs;

        if (action.IsWait)
        {
            var waited = state.Clone();
            BardMechanics.AdvanceTo(ref waited, action.WaitUntilMs, ref emitter);
            nextState = waited;
            effectiveAtMs = action.WaitUntilMs;
            return !emitter.Stopped;
        }

        var spec = BardActionTable.Find(action.ActionId);
        if (spec is null)
            return false;

        // 生效时刻：读条动作加读条时长，瞬发动作就在提交时刻。
        // **它不等于 `NowMs`** 只对读条成立——这是本内核与玩具机制最重要的差别。
        var effective = EffectiveInstantOf(state.NowMs, spec);
        effectiveAtMs = effective;

        var next = state.Clone();

        // 先把时间推进到生效时刻：所有的到期、恢复、跳伤都在这段里结算。
        // **走带事件的重载**：这段里可能正好跨过诗心边界，而那条判定要被裁决。
        BardMechanics.AdvanceTo(ref next, effective, ref emitter);
        if (emitter.Stopped)
            return false;

        // 复唱组：用掉一层，并让**这一发**的单次复唱跟着此刻的动作速度走。
        //
        // 这是动作速度唯一的落点：`GcdDurationMs` 只是一个读数，真正决定"下一发什么时候能按"的是
        // 本槽位的 `Charges`/`NextChargeAtMs`。只写 `GcdDurationMs` 会被复唱门禁原样盖掉。
        var groupKey = BardActionTable.GroupKeyOf(spec);
        var groupIndex = next.IndexOfRecastGroup(groupKey);
        if (groupIndex >= 0)
        {
            var perCharge = spec.RecastMs;
            if (spec.IsGcd)
            {
                // 基准档在这里读，**不是** `state.GcdDurationMs`：后者是上一发算出来的结果，
                // 拿它再乘一次速度就是二次缩放（0.84 会变成 0.7056）。
                var baseline = GeneratedFacts.GcdSlotMs;
                perCharge = (long)Math.Round(baseline * BardMechanics.ActionSpeedMultiplier(next));
            }

            next.RecastGroups[groupIndex].ConsumeCharge(effective, perCharge);
        }

        // GCD 的剩余量从**复唱槽**派生，不另存一份算术。
        if (spec.IsGcd && groupIndex >= 0)
        {
            var group = next.RecastGroups[groupIndex];
            next.GcdDurationMs = group.PerChargeMs;
            next.GcdRemainingMs = group.RemainingToNextChargeMs(effective);
        }
        else if (spec.IsGcd)
        {
            // 没有 GCD 复唱组（只有玩具内核会这样）：退回基准档乘速度。
            var gcd = (long)Math.Round(GeneratedFacts.GcdSlotMs * BardMechanics.ActionSpeedMultiplier(next));
            next.GcdDurationMs = gcd;
            next.GcdRemainingMs = gcd;
        }

        // 动画锁：**每一发都要设，GCD 也一样。** 它挡的是"这一发之后还能不能马上再按"。
        // 世界侧 `UseAction` 对三种 kind 一视同仁地抬高 `_animationLockMs`，而 `IsReady` 要求它归零——
        // 于是真机上"GCD 之后立刻接一发 oGCD"要等那 600 ms，本内核若只给 oGCD 记账，
        // 就会认为 GCD 与 oGCD 可以同刻连打，而这一点在任何读数上都不显形（只是搜索多出了一些假分支）。
        next.AnimationLockRemainingMs = Math.Max(next.AnimationLockRemainingMs, spec.AnimationLockMs);

        // **条件快照**：世界侧在**改量谱之前**拍下 `castGauge`，之后所有"这一发该不该挂状态"
        // 都问那一份快照（`SimulatedCombatWorld.Action.cs` 的 `var castGauge = CurrentGauge;`
        // 紧接着 `ShouldApplyStatus(..., castGauge)`）。这里必须拍同一份，否则两边判的不是同一件事。
        //
        // 唯一的消费者是 `apex-arrow` 的"灵魂之声 ≥ 80 才授予 2692（爆破箭预备）"：
        // 那一发自己的量谱效果是 `soul-voice delta = -100`，先改量谱再判条件 ⇒ 条件恒假
        // ⇒ 爆破箭在**整条规划链上**从来没有被规划过（实测三场爆发窗里的 blast-arrow 都是 0）。
        var conditionState = next;

        // 量谱效果：换歌、加减诗心/灵魂之声、清尾声。
        ApplyGaugeEffects(ref next, spec, effective, in conditionState);

        // 状态施加：按世界的三段顺序——量谱效果 → 状态 → （本内核没有累积规则）。
        // 但**条件**读的是那三段之外的前置快照，见 `conditionState`。
        if (!ApplyStatuses(ref next, spec, action, effective, in conditionState, ref emitter))
        {
            nextState = state;
            return false;
        }

        // 与世界相同：二选一资源按声明顺序消耗首个存在项，不双吃。
        foreach (var consumed in spec.ConsumedStatuses)
        {
            if (BardMechanics.IndexOfSelfStatus(next, consumed) < 0)
                continue;
            BardMechanics.ConsumeSelfStatus(ref next, consumed);
            if (spec.ConsumeOnlyFirstAvailableStatus)
                break;
        }

        // **义务推进**：这一发的生效效果可能完成一条动作义务 / 效果义务 / 触发要求。
        //
        // 放在状态定稿之前：义务进度是状态的一部分（`ValueEquals` 逐格比），
        // 晚一步写就等于把"这一发做了义务"这件事丢掉。
        //
        // 判的是 `effective`（生效时刻），不是 `state.NowMs`——契约与 WP2 的判据都是生效时刻。
        BardMechanics.AdvanceObligations(ref next, spec.ActionId, effective, effective, action.Target.Enemy);

        nextState = next;
        return true;
    }

    /// <summary>
    /// 施加本动作声明的状态。返回 <c>false</c> 表示状态表满了——那是一次**失败**，
    /// 不是"静默跳过"（世界侧同一条语义：半挂的状态比失败更糟）。
    ///
    /// <para>
    /// proc 节拍里的"第几次提交"读 <see cref="PlannerState.ActionUseCounts"/>：它按动作 id 记
    /// **成功提交次数**（世界侧 <c>_usedActionCounts</c> 的同口径），不是全局命中数。
    /// 少了这半边，鹰眼（每 3 次）与重射（每 5 次）会永远在第 1 次就成立，于是每次打都挂一条新 buff。
    /// </para>
    /// <para>
    /// <b>计数对所有动作生效，不只对有状态的那些。</b>
    /// 确保未声明状态的动作同样正确累计成功提交次数。
    /// </para>
    /// </summary>
    private static bool ApplyStatuses(
        ref PlannerState state,
        in BardActionSpec spec,
        in PlanAction action,
        long effectiveAtMs,
        in PlannerState conditionState,
        ref PlanEventEmitter emitter)
    {
        var useOrdinal = state.ActionUseCountOf(spec.ActionId) + 1;
        var target = action.Target.IsEnemy ? action.Target.Enemy : PlanTargetId.None;
        var bonus = BardMechanics.PlanStatusBonus.At(in state, effectiveAtMs);

        if (spec.AppliedStatuses.Length == 0)
        {
            // 没有状态要挂，但**这一发确实发生了**：次数照记。
            state.RecordActionUse(spec.ActionId);
            return true;
        }

        // proc 裁决**先算一次**，两个循环共用：判据是随机的（`JudgeProcForStatus`），
        // 两处各判一次会抽到两个不同结果——"预检放行、施加不给"或反过来，两条路都不红。
        Span<int> applied = stackalloc int[spec.AppliedStatuses.Length];
        var appliedCount = 0;
        for (var index = 0; index < spec.AppliedStatuses.Length; index++)
        {
            var status = spec.AppliedStatuses[index];
            var procAllowed = BardMechanics.JudgeProcForStatus(status, effectiveAtMs, useOrdinal, ref emitter);
            if (!BardMechanics.ShouldApplyStatus(conditionState, status, procAllowed, target))
                continue;
            applied[appliedCount++] = index;
        }

        // 这一发里有判定没被裁决：**整发不提交**（连"次数"也不记——那一发没有发生）。
        if (emitter.Stopped)
            return false;

        for (var index = 0; index < appliedCount; index++)
        {
            if (!BardMechanics.TryApplyStatus(ref state, spec.AppliedStatuses[applied[index]], effectiveAtMs, target, bonus))
                return false;
        }

        // 成功提交之后才推进次数（与世界的 `RecordActionUsed` 同一时刻）。
        // 失败路径（上面 return false）**不**推进：那一发没有发生。
        state.RecordActionUse(spec.ActionId);
        return true;
    }

    /// <summary>
    /// 一个动作从某个提交时刻开始，**何时生效**：读条动作加读条时长，瞬发动作**就在提交时刻生效**。
    ///
    /// <para>
    /// 单独抽成一个静态方法，是为了让"生效时刻 ≠ 提交时刻"这条契约能被直接测到：
    /// 机制约束落在生效时刻上，如果它可以被简化成 <c>NowMs</c>，读条就完全从模型里消失了。
    /// </para>
    /// <para>
    /// <b>瞬发动作不加动画锁。</b> 动画锁是"这一发**之后**还要占多久手"，不是"这一发之前要等多久"——
    /// 世界侧的 <c>UseAction</c> 就是把效果落在提交那一毫秒、再把 <c>_animationLockMs</c> 抬高去挡**下一发**。
    /// 把动画锁加在生效时刻上会有两个难以察觉的后果：
    /// </para>
    /// <list type="bullet">
    /// <item><description>每一个 GCD 之间凭空多出 600 ms（2 500 → 3 100），整场 GCD 数少 24%
    /// ——收益曲线整体缩水，而所有相对比较看起来都还正常；</description></item>
    /// <item><description>每一条 DoT 的施加时刻都比世界晚一个动画锁，于是<strong>整个快照与全部跳伤边界平移</strong>，
    /// 同源对账里表现为"世界 30 000 / 内核 30 600"这种常数偏差。</description></item>
    /// </list>
    /// </summary>
    public static long EffectiveInstantOf(long nowMs, in BardActionSpec spec) => nowMs + spec.CastMs;

    /// <summary>
    /// <c>(fromMs, toMs]</c> 这一段里有没有任何一刻落在**已声明的锁行动区间**内。
    ///
    /// <para>
    /// 端点口径跟 <see cref="PlanConstraintSet.IsProhibitedOver"/> 完全一致：等待覆盖
    /// <c>(fromMs, toMs]</c>（左开右闭），锁覆盖 <c>[StartMs, EndMs)</c>。于是"刚好等到锁开始
    /// 那一毫秒"（<c>toMs == StartMs</c>）合法——两段相接不相交；"落到锁中间"与"跨过锁末"都不合法。
    /// </para>
    /// <para>
    /// 实现上不做逐毫秒扫描：对每条锁区间判一次相交即可，条数是 `TimelineEventCount`（个位数）。
    /// 这也解释了为什么它不复用 <see cref="PlannerState.IsInsideDeclaredActionLockWindow"/>——
    /// 那个是点查询，区间判定要靠两端的比较。
    /// </para>
    /// </summary>
    private static bool SpansDeclaredActionLock(in PlannerState state, long fromMs, long toMs)
    {
        if (toMs <= fromMs)
            return false;

        for (var index = 0; index < state.TimelineEventCount; index++)
        {
            var slot = state.TimelineEvents[index];
            if (slot.Kind != PlanTimelineEventKind.ActionLockWindow || !slot.Stamp.IsReliable)
                continue;

            // 终点不可用时按"一直锁着"读，与点查询那边同口径。
            var start = slot.AtMs;
            var end = PlannerClock.IsKnown(slot.EndMs) && slot.EndMs > slot.AtMs
                ? slot.EndMs
                : long.MaxValue;

            // 半开区间相交：锁是 [start, end)，等待是 (from, to]，两者有交集当且仅当
            // 存在整数毫秒 t 同时满足 start <= t < end 与 from < t <= to。
            // 也就是 max(start, from + 1) <= min(end - 1, to)。
            //
            // 拆成两个比较而不是真的算 max/min：`end` 可能是 `long.MaxValue`（终点未知），
            // 而 `long.MaxValue - 1` 虽然不溢出、`from + 1` 在极端值上会——保持纯比较更省心。
            if (start > toMs)
                continue;
            if (fromMs >= end)
                continue;

            // 到这里两段[大致]重叠，只剩一种合法情形要排掉：等待**正好结束在锁开始**那一刻
            // （toMs == start）。那时 (from, to] 与 [start, end) 相接而不相交。
            if (toMs == start)
                continue;

            return true;
        }

        return false;
    }

    private static void ApplyGaugeEffects(
        ref PlannerState state,
        in BardActionSpec spec,
        long effectiveAtMs,
        in PlannerState conditionState)
    {
        foreach (var effect in spec.GaugeEffects)
        {
            // 条件读**改量谱之前**的那份快照（世界侧同一个 `castGauge`）。
            //
            // 有一格真的靠它：`empyreal-arrow` 的"诗心 +1"条件是 `active-song != 0`，
            // 而同一发的量谱效果里可能有换歌。用改之后的状态判会把"换个歌顺手攒诗心"
            // 判成另一种结果——两边不能各判一份。
            if (effect.Condition is { } condition && !BardMechanics.Satisfies(conditionState, condition))
                continue;

            switch (effect.Kind)
            {
                case "set" when effect.Field == "active-song":
                    BardMechanics.SingSong(ref state, effect.Value, effectiveAtMs);
                    break;
                case "add" when effect.Field == "soul-voice":
                    var soulVoice = BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice);
                    var nextSoulVoice = Math.Clamp(soulVoice + effect.Delta, 0, BardMechanics.MaxSoulVoice);
                    state.SetGauge(PlanGaugeField.SoulVoice, nextSoulVoice, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    break;
                case "add" when effect.Field == "repertoire":
                    if (effect.Delta > 0)
                        BardMechanics.GrantRepertoire(ref state, effect.Delta, effectiveAtMs);
                    else
                        BardMechanics.ConsumeRepertoire(ref state, effect.Delta, effectiveAtMs);
                    break;
                case "clear-codas":
                    state.SetGauge(PlanGaugeField.CodaMage, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    state.SetGauge(PlanGaugeField.CodaArmy, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    state.SetGauge(PlanGaugeField.CodaWanderer, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
                    break;
                default:
                    // 本职业没有这个字段：不改（与"效果不发生"同义）。
                    break;
            }
        }
    }

    /// <summary>把状态推进到某一刻：量谱侧的到期与判定全部转交给 <see cref="BardMechanics.AdvanceTo"/>。</summary>
    private static void Advance(ref PlannerState state, long toMs) => BardMechanics.AdvanceTo(ref state, toMs);

    /// <summary>
    /// 一段区间的收益 = 这个动作自身的效果 + 区间内的被动累积（DoT 跳伤）。
    ///
    /// <para>
    /// 契约要求它"**同时**包含被动累积与这个动作自身的效果"。只算前者会让"挂着两条 DoT 时补一发"
    /// 与"什么都没挂时补一发"同价，于是搜索学不到"补 DoT 是投资"——而两条分支的
    /// <c>CumulativeReward</c> 看起来都正常。算式集中在 <see cref="BardRewardModel"/>，
    /// 本方法只做转交：两处各算一遍就等于两个真相。
    /// </para>
    /// </summary>
    public float RewardOfTransition(in PlannerState before, in PlanAction action, in PlannerState after, long fromMs, long toMs) =>
        BardRewardModel.TransitionReward(before, action, fromMs, toMs);

    /// <summary>
    /// 同一笔收益的三段拆账：自身直伤 / DoT 跳伤 / 团队支援窗增量。
    ///
    /// <para>
    /// 它是 <see cref="RewardOfTransition"/> 的**同一笔账**换个形状，不是另一个算子：
    /// 三段之和逐位等于那个返回值（<c>BardRewardTests.TransitionRewardSplitAlwaysSumsToTheTotal</c> 守着）。
    /// 独立出一个方法而不是改接口，是因为契约里的收益只有一个标量——
    /// 拆账是**对账用的读数**，不该变成第二个"真实收益"让下游二选一。
    /// </para>
    /// </summary>
    public PlanRewardSplit RewardSplitOfTransition(in PlannerState before, in PlanAction action, long fromMs, long toMs) =>
        BardRewardModel.TransitionRewardSplit(before, action, fromMs, toMs);

    /// <summary>
    /// 搜索区间剩余部分的收益。**算不出就是 <see cref="float.NaN"/>，不是 0。**
    ///
    /// <para>
    /// <c>0</c> 表示"确实没有未来了"，用它顶替"我不知道"会让每个末端都被断言成"到此为止值 0"，
    /// 而 <c>Score</c> 仍然自洽、差值恒等式仍然成立，所以**没有任何可见症状**。
    /// </para>
    /// </summary>
    public float HorizonScore(in PlannerState state, long horizonMs) =>
        BardRewardModel.HorizonScore(state, horizonMs);

    /// <inheritdoc />
    public bool IsTerminal(in PlannerState state, long horizonMs) =>
        state.IsDead || state.IsCombatEnded || state.NowMs >= horizonMs || state.HasCombatEndedBy(state.NowMs);

    /// <summary>
    /// 下一个有意义事件：读条结束、动画锁结束、GCD 就绪、复唱恢复一层、歌/Muse/Ethos 到期、战斗终止、视界。
    /// 取**最早**的那个，且严格晚于当前时刻（否则搜索会在原地打转）。
    ///
    /// <para>
    /// **"哪一刻"与"哪一类"必须出自同一份规则**：两者都问 <see cref="BardEventSchedule"/>。
    /// 只算时刻、把种类恒写成 <see cref="PlanEventKind.GcdReady"/> 会让
    /// 同刻多类事件在推演里退化成同一类，<see cref="PlanEventOrder"/> 的总序**在推进路径上无人消费**。
    /// </para>
    /// <para>
    /// 推进不物化成 <see cref="PlanAction.Wait"/>：那是候选域里的一等动作，要过 <see cref="IsLegal"/>；
    /// 而"时间跨到下一个机制边界"不是动作，它是 <see cref="PlanStep.Advance"/>。
    /// </para>
    /// </summary>
    public bool AdvanceToNextEvent(in PlannerState state, long horizonMs, out PlannerState nextState, out PlanEventKey atMs)
    {
        if (!BardEventSchedule.TryResolve(state, horizonMs, out atMs))
        {
            nextState = state;
            return false;
        }

        // 双保险：事件表已经只收严格未来的候选，这里再挡一次零推进。
        // 搜索侧也挡（`PlanOracle.ExpandToNextEvent`），三处都挡是因为这一条的自环代价是整个穷举。
        if (atMs.DueAtMs <= state.NowMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        // **GCD 已经是好的时候，这里**不**挡。**
        //
        // 把"GCD 就绪就不许推进"写成这里的门会与机制原语冲突：推进步跨过的是
        // "这段里没有别的机制事件"，而 GCD 就绪意味着这段时间里本来可以出一发，
        // 让它跨过去方案就变成"站着不动等 DoT 自己跳"，被动收益照算，于是这条边
        // 在搜索眼里比"现在出一发"更值钱（实测同一帧 1888.8 对 1503.6）。
        //
        // **这道门属于搜索层，不属于这里。** `AdvanceToNextEvent` 是机制原语：复唱恢复、义务截止、
        // 读条结束、动画锁结束都要靠它走过去，而这些推进与"这段时间里能不能出 GCD"
        // 无关。放在这里挡会连带挡掉 33 条既有语义（实测 `BardEventScheduleTests`
        // 等 33 条转红）。"什么时候该推进、什么时候该出招"是**搜索的取舍**，
        // 所以这条规则在 `PlanDeadlineSearch` 的推进边上，不在这里。
        var advanced = state.Clone();
        Advance(ref advanced, atMs.DueAtMs);
        nextState = advanced;
        return nextState.NowMs > state.NowMs;
    }

    /// <summary>
    /// **按场景枚举的推进**：这一段里跨过的机会节点（诗心边界、鹰眼判定）交给
    /// <paramref name="source"/> 裁决，而不是走 `floor(n·p)` 单轨迹。
    ///
    /// <para>
    /// 为什么推进也需要它：诗心判定落在歌的 3 秒计时器上，而"推进到下一个事件"正是跨过它的地方。
    /// 只给动作边加场景、推进边仍走求积，会让**大部分判定**还是那条单轨迹——
    /// 于是"按场景枚举"只覆盖了一小半，读数上却看不出差别。
    /// </para>
    /// <para>
    /// <paramref name="source"/> 为 <c>null</c> 时与无场景那条逐位一致。
    /// </para>
    /// </summary>
    public bool AdvanceToNextEvent(
        in PlannerState state,
        long horizonMs,
        IPlanRandomSource? source,
        out PlannerState nextState,
        out PlanEventKey atMs)
    {
        if (source is null)
            return AdvanceToNextEvent(state, horizonMs, out nextState, out atMs);

        if (!BardEventSchedule.TryResolve(state, horizonMs, out atMs))
        {
            nextState = state;
            return false;
        }

        if (atMs.DueAtMs <= state.NowMs)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        var emitter = new PlanEventEmitter(sink: null, epoch: 0, source);
        var advanced = state.Clone();
        BardMechanics.AdvanceTo(ref advanced, atMs.DueAtMs, ref emitter);

        // 场景来源在推进途中撞上"答不了"时，这一段的裁决就被跳过了——那会让
        // 场景枚举悄悄退回求积且不留痕迹。**停下并报告没有推进**，让调用方看到这一条走不通，
        // 而不是拿一个混合口径的状态继续算。
        if (emitter.Stopped)
        {
            nextState = state;
            atMs = default;
            return false;
        }

        nextState = advanced;
        return nextState.NowMs > state.NowMs;
    }

    /// <summary>
    /// 视界截断补偿。**只有"确实没有未来"时才返回 0**（战斗结束、越过已知终点、已死）——
    /// 那三种情形下 <c>0</c> 是精确读数，不是占位。其余一律 <see cref="float.NaN"/>：
    /// 精确的 <c>V</c> 要把这个状态到终点的整个 MDP 解出来，而本方法拿到的是一个状态、不是一棵树。
    /// </summary>
    public float EstimateTerminalValue(in PlannerState state, long horizonMs) =>
        BardRewardModel.TerminalValue(state, horizonMs);

    /// <summary>
    /// 训练标签 <c>ReturnToGo</c>：仍然是 <see cref="float.NaN"/>。
    ///
    /// <para>
    /// 它与 <see cref="EstimateTerminalValue"/> 是**同一个函数作用在不同的参上**（契约原文），
    /// 所以前者的可算性一旦确定，后者不会更宽：精确期望收益需要解 MDP，本内核不提供。
    /// 为了"看起来完整"填 0 会把未知伪装成已知，换个方法名也改变不了这一点。
    /// </para>
    /// </summary>
    /// <remarks>
    /// **实现必须与 <see cref="EstimateTerminalValue"/> 是同一个函数。**
    ///
    /// <para>
    /// 若硬编码 `float.NaN`，就会与上面的断言矛盾：
    /// 同一个状态（战斗已结束）上 `TerminalValue = 0` 而 `ReturnToGo = NaN`。
    /// </para>
    /// <para>
    /// 契约（`planner-v1.md`）的原话是："'对任何状态都令 `TerminalValue(s) = ReturnToGo(s)`'
    /// 不是另一种合理实现，**它就是定义本身**"。所以"后者一律 `NaN`、前者有时可读"
    /// 不是"保守"，是**定义分叉**。
    /// </para>
    /// <para>
    /// </para>
    /// <para>
    /// 实现方式是**直接委托**：不是"再写一遍算式"，而是让它们真的是同一个函数——
    /// 那正是契约定下的关系。需要解 MDP 的部分（非末端状态）仍然返回 `NaN`，
    /// 那是两侧一致的立场。
    /// </para>
    /// </remarks>
    public float EstimateReturnToGo(in PlannerState state, long horizonMs) =>
        EstimateTerminalValue(state, horizonMs);

    /// <summary>
    /// 动作转移的唯一入口，带事件与显式随机裁决。
    ///
    /// <para>
    /// 与默认实现的区别只有一处：推进到生效时刻的那段走
    /// <see cref="BardMechanics.AdvanceTo(ref PlannerState, long, ref PlanEventEmitter)"/>，
    /// 于是切片里发生的到期、充能、诗心判定、DoT 跳伤都会以事件出现。
    /// **收益仍由同一个 <see cref="BardRewardModel.TransitionReward"/> 算**——
    /// "事件"是同一段结算的另一种读法，不是第二套算术。
    /// </para>
    /// <para>
    /// <b>随机策略由 <paramref name="outcome"/> 是否声明决定</b>（见 <see cref="PolicyFor"/>）：
    /// 世界给了裁决就走 <see cref="PlanRandomPolicy.Explicit"/>，没给就走
    /// <see cref="PlanRandomPolicy.Quadrature"/>。这不是隐式约定，是契约要求的那条分工——
    /// "这条轨迹到底发生了什么"只有世界能回答，而"这条候选值多少"必须由规划给出确定的期望，
    /// 否则搜索会在第一个歌边界断掉。命中未裁决的判定时返回
    /// <see cref="PlanTransitionResult.Pending"/>，**半条转移不提交**。
    /// </para>
    /// </summary>
    public PlanTransitionResult ApplyAction(
        in PlannerState state,
        in PlanAction action,
        in PlanRandomOutcome outcome,
        IPlanEventSink? events)
    {
        var emitter = new PlanEventEmitter(events, epoch: 1, PolicyFor(outcome), outcome);

        if (!ApplyCore(state, action, ref emitter, out var nextState, out var effectiveAtMs))
        {
            // 停下来等裁决与"这一发没效果"是两件不同的事：前者不是死路。
            return emitter.Stopped
                ? PlanTransitionResult.Pending(state, emitter.RandomRequest)
                : PlanTransitionResult.Invalid(state, "action produced no effect");
        }

        var reward = RewardOfTransition(state, action, nextState, state.NowMs, effectiveAtMs);
        return new PlanTransitionResult(nextState, effectiveAtMs, reward, emitter.RandomRequest);
    }

    /// <summary>
    /// **按场景枚举的动作转移**：机会节点交给 <paramref name="source"/> 裁决。
    ///
    /// <para>
    /// 这是替掉 `floor(n·p)` 单轨迹的那条路（<see cref="PlanRandomPolicy.Scenario"/>）。
    /// 与 <see cref="ApplyAction(in PlannerState, in PlanAction, in PlanRandomOutcome, IPlanEventSink?)"/>
    /// 的差别只有一处：裁决来源从"世界给的那一个 outcome"换成"这条世界线"。**结算规则仍是
    /// 同一个 <see cref="ApplyCore"/>**——两份机制的分叉不会有任何断言看得见。
    /// </para>
    /// <para>
    /// <b>它与 Explicit 档不是一回事。</b>Explicit 是"世界告诉我发生了什么"；这里是
    /// "我假设发生了这条世界线上的事"。前者停下来等，后者继续算。认证与重放只许用前者。
    /// </para>
    /// <para>
    /// <paramref name="source"/> 为 <c>null</c> 时与 <see cref="Apply"/> 逐位一致（退回求积）。
    /// </para>
    /// </summary>
    public bool Apply(
        in PlannerState state,
        in PlanAction action,
        IPlanRandomSource? source,
        out PlannerState nextState,
        out long effectiveAtMs)
    {
        if (source is null)
            return Apply(state, action, out nextState, out effectiveAtMs);

        var emitter = new PlanEventEmitter(sink: null, epoch: 0, source);
        return ApplyCore(state, action, ref emitter, out nextState, out effectiveAtMs);
    }

    /// <summary>
    /// 时间推进的唯一入口，带事件：逐段走 <see cref="BardEventSchedule"/>，
    /// 每段用同一个 <see cref="RewardOfTransition"/> 计价。
    /// </summary>
    public PlanTransitionResult AdvanceTo(
        in PlannerState state,
        long toMs,
        in PlanRandomOutcome outcome,
        IPlanEventSink? events)
    {
        if (!PlannerClock.IsKnown(toMs))
            return PlanTransitionResult.Invalid(state, "advance target time is unknown");

        if (toMs <= state.NowMs)
            return PlanTransitionResult.Invalid(state, "advance must move strictly forward");

        var emitter = new PlanEventEmitter(events, epoch: 1, PolicyFor(outcome), outcome);
        var current = state;
        var reward = 0f;

        while (current.NowMs < toMs)
        {
            var stepToMs = toMs;
            if (BardEventSchedule.TryResolve(current, toMs, out var at) && at.DueAtMs > current.NowMs)
                stepToMs = at.DueAtMs;

            var before = current;
            var next = current;
            BardMechanics.AdvanceTo(ref next, stepToMs, ref emitter);

            // 这一段里有判定没被裁决：整段作废，把分布交回。**不提交半段**——
            // 诗心层数与复唱推进都依赖裁决结果，先提交一半就是造一个既没发生也不干净的状态。
            if (emitter.Stopped)
                return PlanTransitionResult.Pending(state, emitter.RandomRequest);

            if (next.NowMs <= before.NowMs)
                return PlanTransitionResult.Invalid(current, "advance did not move forward");

            var segment = RewardOfTransition(before, default, next, before.NowMs, next.NowMs);
            if (float.IsNaN(segment))
                return PlanTransitionResult.Invalid(state, "advance reward is unreadable");

            reward += segment;
            current = next;
        }

        return new PlanTransitionResult(current, toMs, reward, emitter.RandomRequest);
    }

    /// <summary>
    /// **按场景枚举的时间推进**：机会节点交给 <paramref name="source"/> 裁决。
    ///
    /// <para>
    /// 与 <see cref="Apply(in PlannerState, in PlanAction, IPlanRandomSource?, out PlannerState, out long)"/>
    /// 同一个口径（<see cref="PlanRandomPolicy.Scenario"/>），也同一个循环结构：逐段走
    /// <see cref="BardEventSchedule"/>、每段用同一个 <see cref="RewardOfTransition"/> 计价。
    /// **两处唯一的差别是裁决来源**——求积换成"这条世界线"。
    /// </para>
    /// <para>
    /// <paramref name="source"/> 为 <c>null</c> 时与
    /// <see cref="AdvanceTo(in PlannerState, long, in PlanRandomOutcome, IPlanEventSink?)"/> 逐位一致。
    /// </para>
    /// </summary>
    public PlanTransitionResult AdvanceTo(
        in PlannerState state,
        long toMs,
        IPlanRandomSource? source,
        IPlanEventSink? events)
    {
        if (source is null)
            return AdvanceTo(state, toMs, PlanRandomOutcome.None, events);

        if (!PlannerClock.IsKnown(toMs))
            return PlanTransitionResult.Invalid(state, "advance target time is unknown");

        if (toMs <= state.NowMs)
            return PlanTransitionResult.Invalid(state, "advance must move strictly forward");

        var emitter = new PlanEventEmitter(events, epoch: 1, source);
        var current = state;
        var reward = 0f;

        while (current.NowMs < toMs)
        {
            var stepToMs = toMs;
            if (BardEventSchedule.TryResolve(current, toMs, out var at) && at.DueAtMs > current.NowMs)
                stepToMs = at.DueAtMs;

            var before = current;
            var next = current;
            BardMechanics.AdvanceTo(ref next, stepToMs, ref emitter);

            // 来源答不了这一处判定（尚未覆盖到的接缝）时停下：段内后果一个都还没提交，
            // 把已走到的干净状态交出去，不造一个半截状态。
            if (emitter.Stopped)
                return PlanTransitionResult.Invalid(current, "the scenario source does not cover this seam");

            if (next.NowMs <= before.NowMs)
                return PlanTransitionResult.Invalid(current, "advance did not move forward");

            var segment = RewardOfTransition(before, default, next, before.NowMs, next.NowMs);
            if (float.IsNaN(segment))
                return PlanTransitionResult.Invalid(state, "advance reward is unreadable");

            reward += segment;
            current = next;
        }

        return new PlanTransitionResult(current, toMs, reward, emitter.RandomRequest);
    }

    /// <summary>
    /// 随机策略：<paramref name="outcome"/> 声明了就走 Explicit，否则走 Quadrature。
    ///
    /// <para>
    /// <b>为什么不加一个 policy 参数。</b>那会让每个调用点都得回答"我现在是哪一个"，
    /// 而正确答案其实**由它有没有裁决决定**——有裁决就只许用裁决（世界/认证口径），
    /// 没裁决就只许求期望（规划口径）。多一个参数只会多一种把两者搞反的方式。
    /// </para>
    /// </summary>
    private static PlanRandomPolicy PolicyFor(in PlanRandomOutcome outcome) =>
        outcome.IsDeclared ? PlanRandomPolicy.Explicit : PlanRandomPolicy.Quadrature;
}
