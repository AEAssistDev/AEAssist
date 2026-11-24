using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一个 KPI 采样帧：一次求值结束时那份只读事实的快照（采样时刻在调度器执行之后，这一帧的动作已经提交）。
/// 事实面来自采样器专用的观测层（每帧刷新，不是策略那份只在 lane 打开时才刷新的）；时刻与剩余都是毫秒。
/// </summary>
public readonly record struct BardKpiFrame(
    // 采样时刻（`CombatFrame.Header.SampledAtMs`）：同刻去重、严格递增，与 `BardKpiSampler.Capture` 的键同源。
    long AtMs,
    BardSong Song,
    long SongRemainingMs,
    int Repertoire,
    int SoulVoice,
    int CodaCount,
    long CausticRemainingMs,
    long StormRemainingMs,
    // 这一层 DoT 快照的增伤倍率：采样器按"剩余升到满档"那一帧记下（诊断 / 复算用）。
    float CausticSnapshotMultiplier,
    float StormSnapshotMultiplier,
    long RagingRemainingMs,
    long BattleVoiceRemainingMs,
    long RadiantFinaleRemainingMs,
    // 光明神层数（尾声消耗档）。
    int RadiantFinaleStacks,
    bool HasHawksEye,
    bool HasBarrage,
    bool HasBlastReady,
    bool HasResonantReady,
    bool HasEncoreReady,
    // 返场余音的层数（尾声种类数）。
    int EncoreStacks,
    // 目标附近敌对单位数（AoE 价值）。
    int HostileCount,
    // 队友给玩家的 +15% 支援窗口此刻是否开着，以及还有多久进下一个窗（窗口内为 0）。
    bool PartyBuffActive,
    long NextPartyBuffMs,
    long GcdRemainingMs,
    // 决策期这一格还能插几发 oGCD。
    int RemainingWeaveCapacity,
    bool InCombat,
    bool IsDead,
    // 这一帧 GCD / oGCD lane 有没有给出候选。
    bool HasGcd,
    bool HasOgcd,
    // lane 的最高分候选（null = 没有）与最高分。
    BardAction? GcdCandidate,
    BardAction? OgcdCandidate,
    float GcdScore,
    float OgcdScore,
    // 世界记账累计（毫秒）：时间轴按住玩家 / 死亡，以及免疫窗口。
    long ForcedIdleMs,
    long InvulnerableMs)
{
    /// <summary>从一帧的只读事实装配一行采样；<paramref name="atMs"/> 是采样时刻（发布帧的 `SampledAtMs`）。</summary>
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
