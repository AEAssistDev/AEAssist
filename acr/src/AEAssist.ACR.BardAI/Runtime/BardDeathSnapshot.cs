using AEAssist4.CombatRoutine.Contracts;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// 死亡边沿上的**死前**事实。取自最后一帧还活着的状态，不是死亡后的空状态：
/// 爆发相位、窗口起点、歌/DoT/资源都按死前最后一份读数记录，供恢复分支与报告使用。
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

