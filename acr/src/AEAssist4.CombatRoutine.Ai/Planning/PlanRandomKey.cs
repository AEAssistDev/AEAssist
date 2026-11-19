namespace AEAssist4.CombatRoutine.Ai.Planning;

/// <summary>
/// 一次随机判定的**语义身份**：哪一个接缝、落在哪一刻、同刻的第几个。
///
/// <para>
/// <b>为什么不是"第几次随机调用"。</b> 这是契约随机信息边界点名的陷阱：用自增调用序号做配对，
/// 候选多打一发技能就整体错位，于是"同一条世界线"在两条候选里变成两条不同的运气。
/// 这里改成<b>绝对时刻 + 接缝 + 同刻序号</b>——它对"谁按了什么键"完全免疫：
/// 两条候选只要在同一刻触发同一处判定，拿到的就是同一个 outcome。
/// </para>
/// <para>
/// <b>为什么 <see cref="AtMs"/> 是绝对时刻而不是"歌内第几次"。</b>歌内序号只在一首歌内唯一，
/// 两首歌会在同一序号上撞车；而绝对时刻天然跨歌唯一，且**不用在状态里多存一份计数器**。
/// 起唱时间不同就是不同世界线——这正是应该不同的地方。
/// </para>
/// </summary>
public readonly record struct PlanRandomKey
{
    /// <summary>没有判定。</summary>
    public static PlanRandomKey None { get; } = new(PlanRandomSource.None, PlannerClock.UnknownMs, 0);

    /// <summary>构造一个语义键。</summary>
    /// <param name="source">哪个接缝。</param>
    /// <param name="atMs">判定落在的绝对时刻。</param>
    /// <param name="ordinal">同刻序号（同一刻多处判定时用来区分，通常为 0）。</param>
    public PlanRandomKey(PlanRandomSource source, long atMs, int ordinal = 0)
    {
        Source = source;
        AtMs = atMs;
        Ordinal = ordinal;
    }

    /// <summary>哪个接缝。</summary>
    public PlanRandomSource Source { get; }

    /// <summary>判定落在的绝对时刻。</summary>
    public long AtMs { get; }

    /// <summary>同刻序号。</summary>
    public int Ordinal { get; }

    /// <summary>是否是一个真实的判定（<see cref="PlanRandomSource.None"/> 表示没有）。</summary>
    public bool IsDeclared => Source != PlanRandomSource.None;

    /// <summary>诊断用的短串（英文，符合 AEAS0001）。只在诊断路径上调用，热路径不用。</summary>
    public override string ToString() => IsDeclared
        ? $"{Source}@{AtMs}#{Ordinal}"
        : "none";
}

/// <summary>
/// 随机判定的**接缝**。每一项都是"世界里真有一次掷骰"的地方，不是"某个技能"。
/// </summary>
public enum PlanRandomSource : byte
{
    /// <summary>没有判定。</summary>
    None = 0,

    /// <summary>战歌的诗心判定（挂歌自己的 3 秒计时器）。</summary>
    SongRepertoire = 1,

    /// <summary>武器技能给鹰眼。</summary>
    HawksEye = 2
}
