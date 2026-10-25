namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// plan 层每帧读到的**已有事实**（P4）。这里只搬运 <see cref="BardState"/> 与观测层已经算出来的东西，
/// 不新增状态特征、不读时钟、不碰帧——所以 plan 层不占权重槽位，也不进基因组。
/// 每个字段在 <see cref="BardPolicy"/> 里都有唯一出处（见各条注释）；进入/退出谓词只读这张表，
/// 于是"这一帧 plan 该不该在"可以用纯输入构造出来测。
/// </summary>
public readonly record struct BardPlanInput(
    long ElapsedMs,
    bool TargetAttackable,
    bool BurstWindowOpen,
    int BurstSwitchesReady,
    // 两条 DoT 里较短的剩余毫秒；**任一条不在时记 0**（缺失才是最紧急的刷新，与特征 4 同一口径）。
    long MinDotRemainingMs,
    long NextPartyBuffMs,
    bool PartyBuffActive,
    long RagingRemainingMs,
    // 烈毒咬箭 / 狂风蚀箭各自剩余毫秒（`BardState.CausticRemainingMs` / `StormRemainingMs`），0 = 不在。
    // 与上面的 `MinDotRemainingMs` 同源，但那一条按"缺失记 0"折算，分不出"只剩一条"；
    // `WindowDotClip` 要求**两条都在**，所以直接读两条原值。
    long CausticRemainingMs,
    long StormRemainingMs,
    long GcdRemainingMs);
