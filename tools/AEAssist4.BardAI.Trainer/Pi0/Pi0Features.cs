using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;

namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 的状态特征 f(s)：只读世界的时间轴派生量（时基、SV/Repertoire/Coda/歌、放血充能、DoT 剩余、
/// 爆发与团辅状态、支援窗口、GCD 余量、死亡、各动作就绪位）。
/// 不含 boss 身份、不含 rank / player、不含 parse 的任何标识。
/// 偏差（相对计划 §2）：未加"距窗口 / 距溢出"两项——闭环里时间轴的未来窗口不进策略；溢出比由就绪位与充能间接给出。
/// </summary>
public static class Pi0Features
{
    /// <summary>固定段长度（不含动作就绪位）。</summary>
    private const int FixedCount = 31;

    /// <summary>特征总维数 = 固定段 + 每个 BardAction 一位就绪。</summary>
    public static int Count => FixedCount + BardActions.Count;

    /// <summary>把当前世界的特征写入 <paramref name="dst"/>（长度必须等于 <see cref="Count"/>）。</summary>
    public static void Fill(SimulatedCombatWorld world, Pi0Lane lane, long durationMs, Span<float> dst)
    {
        ArgumentNullException.ThrowIfNull(world);
        if (dst.Length != Count)
            throw new ArgumentException($"feature buffer must be {Count}", nameof(dst));
        dst.Clear();
        var dur = (float)Math.Max(1L, durationMs);
        var now = (float)world.MonotonicTimeMs;
        dst[0] = now / dur;
        dst[1] = Math.Max(0f, dur - now) / dur;
        dst[2] = world.SoulVoice / 100f;
        dst[3] = world.Repertoire / 5f;
        if (world.TryReadGauge(out var payload) && payload.Bard is { } gauge)
            dst[4] = CodaCount(gauge) / 3f;
        // 歌：0=无 1=贤者 2=军神 3=放浪神（BardSong 枚举顺序），落在 5..8。
        dst[5 + (int)world.ActiveSong] = 1f;

        var main = (uint)TrainingWorld.MainTargetObjectId;
        var self = (uint)TrainingWorld.PartyMemberObjectId;
        var blood = BloodCharges(world);
        dst[9] = blood;
        dst[10] = Read(world, BardStatusIds.CausticBite, main, 30000f, out var causticRem) ? 1f : 0f;
        dst[11] = causticRem;
        dst[12] = Read(world, BardStatusIds.Stormbite, main, 30000f, out var stormRem) ? 1f : 0f;
        dst[13] = stormRem;
        Read(world, BardStatusIds.RagingStrikes, self, 20000f, out var raging);
        dst[14] = raging;
        Read(world, BardStatusIds.BattleVoice, self, 20000f, out var battleVoice);
        dst[15] = battleVoice;
        dst[16] = Present(world, BardStatusIds.RadiantFinale, self);
        dst[17] = Present(world, BardStatusIds.Barrage, self);
        dst[18] = Present(world, BardStatusIds.HawksEye, self);
        dst[19] = Present(world, BardStatusIds.BlastArrowReady, self);
        dst[20] = Present(world, BardStatusIds.ResonantArrowReady, self);
        dst[21] = Present(world, BardStatusIds.RadiantEncoreReady, self);
        Read(world, BardStatusIds.WanderersMinuet, self, 20000f, out var minuet);
        dst[22] = minuet;
        Read(world, BardStatusIds.MagesBallad, self, 20000f, out var ballad);
        dst[23] = ballad;
        Read(world, BardStatusIds.ArmysPaeon, self, 20000f, out var paeon);
        dst[24] = paeon;
        dst[25] = world.PartySupportActive ? 1f : 0f;
        dst[26] = world.PartyBurstActive ? 1f : 0f;
        dst[27] = world.GetRemainingGCDMs() / 2500f;
        dst[28] = world.IsPlayerDead ? 1f : 0f;
        dst[29] = Present(world, BardStatusIds.Potion, self);
        dst[30] = lane == Pi0Lane.Ogcd ? 1f : 0f;
        for (var index = 0; index < BardActions.Count; index++)
        {
            if (Pi0Candidates.TryGameId((BardAction)index, out var gameId) && world.IsReady(gameId))
                dst[FixedCount + index] = 1f;
        }
    }

    // 放血充能占比（充能 / 最大充能）；读不到为 0。
    private static float BloodCharges(SimulatedCombatWorld world)
    {
        var max = world.MaxCharges(RReadRowRecorder.BloodletterId);
        return max <= 0 ? 0f : world.CurrentCharges(RReadRowRecorder.BloodletterId) / (float)max;
    }

    // 三个尾声槽里非 None 的个数。
    private static int CodaCount(BardGauge gauge)
    {
        var count = 0;
        if (gauge.Coda1 != BardCoda.None) count++;
        if (gauge.Coda2 != BardCoda.None) count++;
        if (gauge.Coda3 != BardCoda.None) count++;
        return count;
    }

    // 状态在场与否（0/1）。
    private static float Present(SimulatedCombatWorld world, uint status, uint target) =>
        world.TryGetStatus(status, target, out var remaining) && remaining > 0 ? 1f : 0f;

    // 状态剩余时长按 scale 归一化后写出；不在场为 0。返回是否在场。
    private static bool Read(SimulatedCombatWorld world, uint status, uint target, float scale, out float normalized)
    {
        if (world.TryGetStatus(status, target, out var remaining) && remaining > 0)
        {
            normalized = Math.Min(remaining / scale, 4f);
            return true;
        }

        normalized = 0f;
        return false;
    }
}

