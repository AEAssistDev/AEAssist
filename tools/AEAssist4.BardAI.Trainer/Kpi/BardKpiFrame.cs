using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个 KPI 采样帧：一次求值结束时那份只读事实的快照。采样时刻是**调度器执行之后**（这一帧的动作已经提交），
/// 事实面来自采样器专用的观测层（**每帧刷新**，不是策略那份只在 lane 打开时才刷新的），世界的复唱/充能、
/// 被迫空转账与 DoT 快照倍率按同一时刻现读。
/// </summary>
public readonly record struct BardKpiFrame(
    // 采样时刻（`CombatFrame.Header.SampledAtMs`）：同刻去重、严格递增，与 `BardKpiSampler.Capture` 的键同源。
    long AtMs,
    // 这一帧在唱的歌。
    BardSong Song,
    // 当前歌还剩多久（毫秒）。
    long SongRemainingMs,
    // 诗心层数。
    int Repertoire,
    // 灵魂之声。
    int SoulVoice,
    // 尾声种类数。
    int CodaCount,
    // 烈毒咬箭在当前目标上的剩余（毫秒；0 = 没有）。
    long CausticRemainingMs,
    // 狂风蚀箭在当前目标上的剩余（毫秒；0 = 没有）。
    long StormRemainingMs,
    // 烈毒咬箭这一层快照的增伤倍率（采样器按"剩余升到满档"那一帧记下；诊断/复算用）。
    float CausticSnapshotMultiplier,
    // 狂风蚀箭这一层快照的增伤倍率（口径同上）。
    float StormSnapshotMultiplier,
    // 猛者剩余（毫秒）。
    long RagingRemainingMs,
    // 战斗之声剩余（毫秒）。
    long BattleVoiceRemainingMs,
    // 光明神剩余（毫秒）。
    long RadiantFinaleRemainingMs,
    // 光明神层数（尾声消耗档）。
    int RadiantFinaleStacks,
    // 鹰眼 proc 在身。
    bool HasHawksEye,
    // 纷乱箭 proc 在身。
    bool HasBarrage,
    // 爆破箭就绪 proc 在身。
    bool HasBlastReady,
    // 共鸣箭就绪 proc 在身。
    bool HasResonantReady,
    // 返场余音就绪 proc 在身。
    bool HasEncoreReady,
    // 返场余音的层数（尾声种类数）。
    int EncoreStacks,
    // 目标附近敌对单位数（AoE 价值）。
    int HostileCount,
    // 队友给玩家的 +15% 支援窗口此刻是否开着。
    bool PartyBuffActive,
    // 还有多久进下一个支援窗口（毫秒；窗口内为 0）。
    long NextPartyBuffMs,
    // 决策期 GCD 还剩多久转好（毫秒）。
    long GcdRemainingMs,
    // 决策期这一格还能插几发 oGCD。
    int RemainingWeaveCapacity,
    // 是否在战斗中。
    bool InCombat,
    // 玩家此刻是否死亡。
    bool IsDead,
    // 这一帧 GCD lane 有没有给出候选。
    bool HasGcd,
    // 这一帧 oGCD lane 有没有给出候选。
    bool HasOgcd,
    // GCD lane 的最高分候选（null = 没有）。
    BardAction? GcdCandidate,
    // oGCD lane 的最高分候选（null = 没有）。
    BardAction? OgcdCandidate,
    // GCD lane 最高分。
    float GcdScore,
    // oGCD lane 最高分。
    float OgcdScore,
    // 世界记账的被迫空转累计（毫秒；时间轴按住玩家/死亡）。
    long ForcedIdleMs,
    // 世界记账的伤害作废累计（毫秒；免疫窗口）。
    long InvulnerableMs)
{
    /// <summary>从一帧的只读事实装配一行采样；<paramref name="atMs"/> 是**采样时刻**（发布帧的 `SampledAtMs`）。</summary>
    public static BardKpiFrame Create(
        long atMs,
        in BardState state,
        float causticSnapshot,
        float stormSnapshot,
        bool hasGcd,
        bool hasOgcd,
        BardAction? gcdCandidate,
        BardAction? ogcdCandidate,
        float gcdScore,
        float ogcdScore,
        long forcedIdleMs,
        long invulnerableMs) =>
        new(
            atMs,
            state.Song,
            state.SongRemainingMs,
            state.Repertoire,
            state.SoulVoice,
            state.CodaCount,
            state.CausticRemainingMs,
            state.StormRemainingMs,
            causticSnapshot,
            stormSnapshot,
            state.RagingRemainingMs,
            state.BattleVoiceRemainingMs,
            state.RadiantFinaleRemainingMs,
            state.RadiantFinaleStacks,
            state.HasHawksEye,
            state.HasBarrage,
            state.HasBlastReady,
            state.HasResonantReady,
            state.HasEncoreReady,
            state.EncoreStacks,
            state.HostileCount,
            state.PartyBuffActive,
            state.NextPartyBuffMs,
            state.GcdRemainingMs,
            state.RemainingWeaveCapacity,
            state.InCombat,
            state.IsDead,
            hasGcd,
            hasOgcd,
            gcdCandidate,
            ogcdCandidate,
            gcdScore,
            ogcdScore,
            forcedIdleMs,
            invulnerableMs);
}

