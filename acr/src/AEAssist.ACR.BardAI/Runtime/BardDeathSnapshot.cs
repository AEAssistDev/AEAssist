using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死亡边沿上的死前事实：取自最后一帧还活着的状态，不是死亡后的空状态。
/// </summary>
public readonly record struct BardDeathSnapshot(
    long DeathAtMs,
    BardBurstPhase Phase,
    // 死前爆发窗起点；null = 当时没有窗。
    long? WindowStartMs,
    BardSong Song,
    long SongRemainingMs,
    long CausticRemainingMs,
    long StormRemainingMs,
    int SoulVoice,
    int Repertoire,
    int CodaCount,
    long RagingRemainingMs,
    long BattleVoiceRemainingMs,
    long RadiantFinaleRemainingMs);
