namespace AEAssist4.Jobs;

/// <summary>
/// 模拟世界的职业中立条件种类，供动作前提、状态施加、量谱效果与累积规则共用。
/// </summary>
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

    // ── 诗人具名条件入口（通用量谱条件的语义封装） ────────────────

    /// <summary>自己身上存在给定两条状态中的任意一条。</summary>
    public static SimulatedActionCondition OwnsAnyStatus(uint first, uint second) =>
        new(SimulatedConditionKind.OwnsAnyStatus, first, SimulatedGaugeField.None, (int)second);

    /// <summary>当前有活动歌（任一）。等价于"活动歌字段 ≠ 0"。</summary>
    public static SimulatedActionCondition SongActive() =>
        GaugeNotEquals(SimulatedGaugeField.ActiveSong, 0);

    /// <summary>当前活动歌是某一首。等价于"活动歌字段 = 那一首的数值"。</summary>
    public static SimulatedActionCondition ActiveSongIs(int song) =>
        GaugeEquals(SimulatedGaugeField.ActiveSong, (int)song);
}
