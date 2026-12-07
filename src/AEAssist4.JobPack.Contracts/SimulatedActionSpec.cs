namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。
// 模拟环境里的动作类别。与 Contracts 的 `ActionKind` 数值不同也不复用，因为两者管的事不一样：
// 那边是"catalog 怎么声明这个条目"，这边是"世界按哪套复唱规则走"——动作走资源条，道具走普通倒计时。
public enum SimulatedActionKind : byte
{
    Gcd,
    Ogcd,
    Item,
    Potion
}

// 一个动作在模拟环境里的固有属性：复唱多久、几层充能、对谁放、消耗什么、用完挂什么状态。
//
// 它是模拟环境持有的一份技能表，等价于真机上的 Lumina `Action` 表（同一条事实在真机上的来源）：
// 表里的行不随战斗变化，环境按 id 查它，就像真机按 id 查游戏表。所以进世界的是数据不是状态
// （`AGENTS.md` 约定 3）。查不到的 id 一律报不可用——真实环境里"这个技能 CD 好了没"由游戏算，
// 模拟环境里没有游戏数据可查，只能由环境显式持有；"假定就绪"会让等待类规则失去意义（`combat-simulation-dynamics` 第四条）。
//
// 两个 id 的关系：技能表的键是 `ActionId`（也就是提交时真正发出去的那个 id）。`CanonicalId` 是
// catalog 声明的规范 id，两者不同时表示"这个动作在本环境下解析成 `ActionId`"——真实环境里这是等级替换
// （`heavy-shot` 97 在 90 级解析成 `burst-shot` 16495），`Declare` 会据此建一条替换边。
public readonly record struct SimulatedActionSpec(
    // 动作/物品 id，技能表的键。
    uint ActionId,
    // catalog 声明的规范 id；0 表示与 ActionId 相同。不同时建一条 `CanonicalId → ActionId` 的替换边。
    uint CanonicalId,
    // 类别，决定复唱走哪套规则。
    SimulatedActionKind Kind,
    // 单次复唱时长毫秒（一层）。
    float RecastMs,
    // 满充能层数。无充能动作是 1。
    byte Charges,
    // 射程（雅尔姆）。`CheckActionRange` 按它与目标距离比较。
    float RangeYalms,
    // 魔力消耗。`IsResourceSufficient` 只看这一项。
    uint ResourceCost,
    // 单步替换目标 id；0 表示没有替换。多步链由多条规格各自的这一步接起来，世界沿链走到底（防环）。
    // 声明它是无条件替换——相当于真机上 `GetAdjustedActionId` 必然走这一跳；proc 那类条件替换
    // 由场景在需要的时候改声明，世界从不掷骰子（`combat-simulation-dynamics` 的确定性要求）。
    uint ReplacementInto,
    // 咏唱时长毫秒；瞬发是 0（真实事实，不是缺失）。
    long CastMs,
    // 动画锁毫秒；不声明就是 0（瞬间解锁）。
    float AnimationLockMs,
    // 复唱组下标；null 表示"这个动作独占一组"，由 `Declare` 自动分配一个。
    // 共用一个组就是共用复唱计时：所有 GCD 都声明成 `GcdRecastGroup`，与游戏一致。
    ushort? RecastGroup,
    // 学会该动作所需等级。等级是这张表与玩家等级这一个标量算出来的读数，不是随战斗变化的状态：
    // 世界按它算 `IsUnlocked`/`IsLevelEnough`（真机上是 `GetActionStatus(...) != 559`，`MemApiAction.cs:46-49`）。
    // 默认 1 = 任何等级都能用，与引入本字段之前的语义一致。与真实适配器的一处已知分歧（充能上限）：真机的充能上限按等级算（`MemApiAction.cs:202` 报 `GetMaxCharges(GetAdjustedActionId(spellId), PlayerLevel)`），这里一律报 `Charges` 那个常量——`--level=50` 会把满级的充能上限报给读帧的 ACR 作者；今天没有规则读它，影响为零。不实现按等级算充能（那要 Lumina 的 `Action` 表，是物理墙），记在这里免得下次有人把帧上那个数当成"游戏给的"。
    byte Level = 1,
    // 上面那条替换边生效的最低等级；0 = 无条件。非 0 时只是给它加一道"几级起才生效"的门，
    // 替换本身仍是无条件的（见上面 `ReplacementInto`）。
    byte ReplacementMinLevel = 0,
    // 可用性前提：全部满足才可用。null = 无前提（绝大多数动作如此，不给它们付列表分配）。
    IReadOnlyList<SimulatedActionCondition>? Preconditions = null,
    // 提交成功时挂到目标身上的状态：可以多条、每条可以带自己的条件（`Condition` 为 null = 无条件）、
    // 自己的 proc 采样率（`ProcPermille`）、自己的挂载方（`Side`：DoT 挂目标、自身 buff 挂自己）。
    // null = 不挂任何状态（绝大多数动作如此，不给它们付列表分配）。三个动因都是查实的行为：
    // Iron Jaws 要同时刷新毒与风两条 DoT，Apex Arrow 只在灵魂之声 ≥ 80 时授予 Blast Arrow Ready，
    // Burst Shot 按 35% 的概率给鹰眼。
    IReadOnlyList<SimulatedAppliedStatus>? AppliedStatuses = null,
    // 提交成功时对量谱做的变更：可以多条、每条可以带自己的条件（null = 无条件）。
    // null = 这个动作不改量谱（绝大多数动作如此，不给它们付列表分配）；也不用空列表占位——
    // "不改量谱"与"改而不生效"是两件事，读的人不该去分辨一个空集合。
    // 施加顺序：状态 → 量谱效果 → 累积规则，全部在成功路径上、失败路径一个字段都不改。
    IReadOnlyList<SimulatedGaugeEffect>? GaugeEffects = null,
    // 提交成功时从自己身上移除的状态（真机上的"消耗 proc"：辉煌箭吃掉鹰眼、纷乱箭那几发吃掉纷乱箭）。
    // 判定与移除都发生在伤害结算之后——威力/段数取档要看到这一发落下时身上还挂着的那条状态，
    // 先移除再结算会把"纷乱箭的 3 段"算成 1 段。null = 不消耗任何状态（绝大多数动作如此）。
    IReadOnlyList<uint>? ConsumedStatuses = null,
    // 二选一资源按列表优先级消耗首个存在的状态，其余保留；默认仍全部消耗。
    bool ConsumeOnlyFirstAvailableStatus = false)
{
    /// <summary>这个动作的威力（100 级口径）；0 = 不造成伤害（buff/歌/道具）。只用于世界记账与 DoT 快照测试，
    /// 不是 ACR 能读到的事实——ACR 读的是 `ActionStateSnapshot`，那里没有威力。</summary>
    public float Potency { get; init; }
    /// <summary>此战技耗自己的复唱或充能，同时启动和受公共 GCD 限制。</summary>
    public bool UsesAdditionalGlobalCooldown { get; init; }
    /// <summary>此魔法的 GCD 复唱按场景的咏唱速度缩放。</summary>
    public bool UsesSpellSpeed { get; init; }
    /// <summary>
    /// AoE 半径（雅尔姆）；0 = 单体。非 0 时直伤在主目标之外，对圆心（主目标位置）半径内、可选中的其余敌对实体
    /// 各结算一份同样的威力（见 `DealAoeSplash`）。圆形是对扇形/地面圈的统一近似，口径与 AI 估值的
    /// 覆盖数（`BardStateProjector.GreedyCoverage`，半径 5）同一个，两边对"打到几个"才是同一个答案。
    /// </summary>
    public float AoeRadiusYalms { get; init; }
    /// <summary>范围直伤在次要目标上的威力倍率。</summary>
    public float AoeSecondaryPotencyMultiplier { get; init; } = 1f;
    /// <summary>以自身为圆心，只对命中的敌人结算直伤。</summary>
    public bool AoeFromSelf { get; init; }
    /// <summary>非零时使用以玩家为原点、朝向主目标的扇形；半径沿用 AoeRadiusYalms。</summary>
    public float AoeConeHalfAngleRadians { get; init; }
    /// <summary>非零时使用从玩家朝主目标延伸的矩形；长度沿用 AoeRadiusYalms。</summary>
    public float AoeLineHalfWidthYalms { get; init; }
    /// <summary>把目标侧状态同时施加到范围内的其余敌人；自身状态仍只施加一次。</summary>
    public bool AoeAppliesTargetStatuses { get; init; }
    /// <summary>非零时，此动作出手后用实际动作 id 刷新连击，时长为此值（毫秒）。</summary>
    public long ComboDurationMs { get; init; }
    /// <summary>此动作出手后结束连击。未声明刷新或结束的动作会保留当前连击。</summary>
    public bool BreaksCombo { get; init; }
    /// <summary>指定上一段连击仍生效时改用连击威力。</summary>
    public uint ComboFromActionId { get; init; }
    /// <summary>满足连击条件时的威力。</summary>
    public float ComboPotency { get; init; }
    /// <summary>只能选中倒地的小队成员。</summary>
    public bool RequiresDeadPartyMember { get; init; }
    /// <summary>只能选中倒地的友方玩家。</summary>
    public bool RequiresDeadPlayer { get; init; }
    /// <summary>成功时驱散目标身上一条可驱散状态。</summary>
    public bool DispelsTargetStatus { get; init; }
    /// <summary>成功时恢复自身最大 MP 的百分比。</summary>
    public byte RestoreMpPercent { get; init; }
    /// <summary>自身存在此状态时免除本次咏唱并消耗状态；0 表示无。</summary>
    public uint InstantCastStatus { get; init; }
    /// <summary>自身存在此状态时免除本次 MP 消耗并消耗状态；0 表示无。</summary>
    public uint FreeResourceStatus { get; init; }
    /// <summary>成功时消耗指定自身状态的一层；0 表示无。</summary>
    public uint ConsumedStatusStack { get; init; }
    /// <summary>非零时，本次命中推进指定动作的充能进度。</summary>
    public uint ReducedRecastActionId { get; init; }
    /// <summary>推进的充能毫秒数。</summary>
    public long RecastReductionMs { get; init; }

    /// <summary>命中必定暴击且直击；如指定状态，则仅在该状态存在时生效。</summary>
    public bool GuaranteedCriticalDirectHit { get; init; }
    /// <summary>必定暴击且直击所需的自身状态，0 表示无条件。</summary>
    public uint GuaranteedCriticalDirectHitStatus { get; init; }
    /// <summary>GCD：默认 2.5 秒、共享 GCD 复唱组。catalog 里绝大多数 GCD 都是这个形状。</summary>
    public static SimulatedActionSpec Gcd(
        uint actionId,
        uint canonicalId = 0,
        float recastMs = SimulatedActionTiming.GcdRecastMs,
        float rangeYalms = 25f,
        uint replacementInto = 0,
        ushort? recastGroup = SimulatedActionTiming.GcdRecastGroup,
        // 读条与动画锁：诗人绝大多数技能是瞬发，所以读条默认 0。
        // 动画锁默认 600ms：真机探针实测全部诗人动作峰值 535~540ms、整段 608~657ms
        // （`WORLD lock`，`docs/world-probe.md`），0.6s 是这一档动作的锁；`0` 会让世界造不出
        // "oGCD 把 GCD 推后 / 锁里不能插"这两条真机行为。需要"锁恒 0"的用例显式声明 0。
        long castMs = 0,
        float animationLockMs = SimulatedActionTiming.DefaultAnimationLockMs) =>
        new(actionId, canonicalId, SimulatedActionKind.Gcd, recastMs, 1, rangeYalms, 0, replacementInto, castMs,
            animationLockMs, recastGroup);

    /// <summary>oGCD：自带一个独占复唱组（真机上每个能力技有各自的复唱组）。</summary>
    public static SimulatedActionSpec Ogcd(
        uint actionId,
        uint canonicalId = 0,
        float recastMs = SimulatedActionTiming.OgcdRecastMs,
        float rangeYalms = 25f,
        uint replacementInto = 0,
        long castMs = 0,
        float animationLockMs = SimulatedActionTiming.DefaultAnimationLockMs) =>
        new(actionId, canonicalId, SimulatedActionKind.Ogcd, recastMs, 1, rangeYalms, 0, replacementInto, castMs,
            animationLockMs, null);

    /// <summary>道具/药水：普通倒计时，没有充能层数。动画锁默认不声明（0 = 瞬间解锁），既有的裸
    /// `Item(...)` 用例保持原语义；共享药 spec（`BardActionTable.BardPotion`）显式给 1500ms。</summary>
    public static SimulatedActionSpec Item(
        uint itemId,
        SimulatedActionKind kind = SimulatedActionKind.Potion,
        float recastMs = SimulatedActionTiming.ItemRecastMs,
        float animationLockMs = 0f) =>
        new(itemId, 0, kind, recastMs, 1, 0, 0, 0, 0, animationLockMs, null);
}
