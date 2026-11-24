namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

// 条件词汇：以世界自身可判定的事实表达的一条条件。
//
// 它是一份独立、可复用的声明，不是内联在判定里的 if。今天有四个用处：技能表的可用性前提、状态施加的
// 条件、量谱效果的条件、累积规则的条件——四处共用这一份声明与同一个判定（世界里的 `ConditionMet`）。
//
// 词汇是职业无关的：量谱那两条按字段说（`GaugeAtLeast` / `GaugeEquals` / `GaugeNotEquals`），
// 字段的身份与显示名在 `SimulatedGaugeField` 里，字段怎么读在 `JobGaugeModel` 的实现里。
// 所以"歌在唱"这类判断是数据（对活动歌字段判"不等于 0"），不是世界里的一段诗人专属代码。
public enum SimulatedConditionKind : byte
{
    /// <summary>自己身上有某个状态（施加者是自己）。</summary>
    OwnsStatus,
    /// <summary>某个量谱字段不低于阈值。</summary>
    GaugeAtLeast,
    /// <summary>某个量谱字段等于某个值。</summary>
    GaugeEquals,
    /// <summary>某个量谱字段不等于某个值（例如"活动歌不是 0"＝有歌在唱）。</summary>
    GaugeNotEquals,
    /// <summary>自己身上有两条状态中的任意一条。</summary>
    OwnsAnyStatus,
    /// <summary>自己身上某条状态至少 N 层。</summary>
    OwnsStatusWithStacks,
    /// <summary>自己身上没有该状态。</summary>
    LacksStatus,
    /// <summary>有指定状态，或指定量谱不低于阈值。</summary>
    OwnsStatusOrGaugeAtLeast,
    /// <summary>所需动作是仍生效的上一段连击。</summary>
    ComboAfter,
    /// <summary>自己正处于战斗中。</summary>
    InCombat,
    /// <summary>自己身上状态的确切层数。</summary>
    OwnsStatusWithExactStacks,
}

/// <summary>一条条件。只有 <see cref="Kind"/> 对应的那几个字段有意义，其余是 0／<see cref="SimulatedGaugeField.None"/>。</summary>
public readonly record struct SimulatedActionCondition(
    SimulatedConditionKind Kind,
    // OwnsStatus 用。
    uint StatusId,
    // 量谱那三条用。
    SimulatedGaugeField Field,
    // 量谱那三条用：阈值／被比较的值。
    int Value)
{
    /// <summary>自己身上有某个状态（施加者必须是自己，判据与 `FrameQuery.HasOwnedStatus` 同口径）。</summary>
    public static SimulatedActionCondition OwnsStatus(uint statusId) =>
        new(SimulatedConditionKind.OwnsStatus, statusId, SimulatedGaugeField.None, 0);

    /// <summary>用状态的有无表达两种互斥消耗方式。</summary>
    public static SimulatedActionCondition LacksStatus(uint statusId) =>
        new(SimulatedConditionKind.LacksStatus, statusId, SimulatedGaugeField.None, 0);

    /// <summary>额外状态可以代替正常的量谱消耗资格。</summary>
    public static SimulatedActionCondition OwnsStatusOrGaugeAtLeast(uint statusId, SimulatedGaugeField field, int value) =>
        new(SimulatedConditionKind.OwnsStatusOrGaugeAtLeast, statusId, field, value);

    /// <summary>自己身上某条状态至少 <paramref name="minStacks"/> 层（用在"返场余音按尾声种类数取威力"）。</summary>
    public static SimulatedActionCondition OwnsStatusWithStacks(uint statusId, int minStacks) =>
        new(SimulatedConditionKind.OwnsStatusWithStacks, statusId, SimulatedGaugeField.None, minStacks);

    /// <summary>指定动作必须是有效连击的上一段。</summary>
    public static SimulatedActionCondition ComboAfter(uint actionId) =>
        new(SimulatedConditionKind.ComboAfter, actionId, SimulatedGaugeField.None, 0);

    /// <summary>仅在战斗中可用。</summary>
    public static SimulatedActionCondition InCombat() =>
        new(SimulatedConditionKind.InCombat, 0, SimulatedGaugeField.None, 0);

    /// <summary>状态层数必须恰好满足要求。</summary>
    public static SimulatedActionCondition OwnsStatusWithExactStacks(uint statusId, int stacks) =>
        new(SimulatedConditionKind.OwnsStatusWithExactStacks, statusId, SimulatedGaugeField.None, stacks);

    /// <summary>某个量谱字段不低于阈值。</summary>
    public static SimulatedActionCondition GaugeAtLeast(SimulatedGaugeField field, int value) =>
        new(SimulatedConditionKind.GaugeAtLeast, 0, field, value);

    /// <summary>某个量谱字段等于某个值（例如"活动歌是某一首"）。</summary>
    public static SimulatedActionCondition GaugeEquals(SimulatedGaugeField field, int value) =>
        new(SimulatedConditionKind.GaugeEquals, 0, field, value);

    /// <summary>某个量谱字段不等于某个值（例如"有歌在唱"＝活动歌 ≠ 0）。</summary>
    public static SimulatedActionCondition GaugeNotEquals(SimulatedGaugeField field, int value) =>
        new(SimulatedConditionKind.GaugeNotEquals, 0, field, value);

    // ── 诗人那两条的具名入口 ────────────────────────────────────────
    //
    // 它们就是上面那两条通用条件的具名写法，留着是因为技能表与测试读起来更直白
    //（"有歌在唱"比"活动歌不等于 0"更像一句话）。加新职业时照这个形状给那个职业加具名工厂即可，
    // 世界那一侧不需要新词汇。

    /// <summary>
    /// 自己身上有这两条状态中的任意一条。
    ///
    /// 只要两条：真机上这种"二选一"的门今天只有一处（`refulgent-arrow` / `shadowbite` 的
    /// "鹰眼或纷乱箭"），为它造一棵表达式树不划算。真要三条以上时再换形状——那时这条的判据
    /// （两条状态 id）已经不够用了，改起来也不会比现在更晚。
    /// </summary>
    public static SimulatedActionCondition OwnsAnyStatus(uint first, uint second) =>
        new(SimulatedConditionKind.OwnsAnyStatus, first, SimulatedGaugeField.None, (int)second);

    /// <summary>当前有活动歌（任一）。等价于"活动歌字段 ≠ 0"。</summary>
    public static SimulatedActionCondition SongActive() =>
        GaugeNotEquals(SimulatedGaugeField.ActiveSong, 0);

    /// <summary>当前活动歌是某一首。等价于"活动歌字段 = 那一首的数值"。</summary>
    public static SimulatedActionCondition ActiveSongIs(int song) =>
        GaugeEquals(SimulatedGaugeField.ActiveSong, (int)song);
}
