using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// D4 续期价值 `V(s)` 的**特征面**（`brd-utility-v1`）。全部特征只从
/// <see cref="BardRollout"/> / <see cref="BardState"/> / 量谱 / 状态剩余 / 战斗结束时刻派生，
/// **不读时钟、不用随机数**，同一次状态一定给同一组数。
///
/// 为什么特征在包里而不是训练器里：拟合端（训练器）与热路径（束搜索叶子）必须读**同一份**特征定义，
/// 否则"拟合的是 V"与"用的是 V′"会在两次提交之间悄悄分叉。名字数组是契约的一部分（顺序即特征下标，
/// 进 `utilityHash`），只能追加、不能重排（`brd-utility-v1.md`）。
///
/// 归一化全部是确定的整数/浮点算术：比例量落进 O(1)，剩余时长按自己的满值归一，未知值用固定哨兵
/// （见每个特征的注释），**不做任何依赖当前样本的标准化**。
/// </summary>
public static class BardUtilityFeatures
{
    /// <summary>
    /// 战斗结束时刻未知时假装的价值视界（毫秒）：`free` 这类木桩没有 `FightEndMs`，运行期与拟合期都
    /// 用"根帧 + 120 秒"当同一个假想终点，特征 `fightEndKnown` 把它标成 0。
    /// </summary>
    public const long NominalHorizonMs = 120_000;

    /// <summary>特征个数（= <see cref="Names"/> 的长度；装载与拟合都按它校验）。</summary>
    public const int Count = 44;

    /// <summary>
    /// 特征名（**顺序即下标**，进 `utilityHash`）。名字只描述口径，不是 i18n 文案；v1 固定 44 个，
    /// 扩展走 v2，不在 v1 里加可选列。
    /// </summary>
    public static readonly string[] Names =
    [
        "bias",
        "soulVoiceOf100",
        "repertoireOf3",
        "repertoireCapOf4",
        "codaOf3",
        "songWanderers",
        "songMages",
        "songArmys",
        "songNone",
        "songRemainingOf45s",
        "causticRemainingOf45s",
        "stormRemainingOf45s",
        "dotBothPresent",
        "dotMissing",
        "offCausticRemainingOf45s",
        "offStormRemainingOf45s",
        "causticSnapshotDelta",
        "stormSnapshotDelta",
        "blastReady",
        "apexChargeOver80",
        "hawksEyeRemainingOf30s",
        "barrageRemainingOf10s",
        "resonantReadyOf30s",
        "encoreReadyOf30s",
        "encoreStacksOf3",
        "ragingRemainingOf20s",
        "battleVoiceRemainingOf20s",
        "radiantFinaleRemainingOf20s",
        "radiantFinaleStacksOf3",
        "partyBuffActive",
        "nextPartyBuffOf30s",
        "museRemainingOf10s",
        "museStacksOf4",
        "gcdRemainingOf2500ms",
        "nextDotTickOf3000ms",
        "songPhaseOf45s",
        "procPhaseOf5",
        "elapsedOf600s",
        "fightRemainingOf600s",
        "fightEndKnown",
        "targetLifeOf45s",
        "offTargetLifeOf45s",
        "hostileCountOf3",
        "potionBuff",
    ];

    /// <summary>
    /// 写入一份特征向量。<paramref name="fightEndElapsedMs"/> 是**绝对战斗结束时刻**（与
    /// `frame.ElapsedMs` 同一根轴；≤ 0 = 不知道，按 <see cref="NominalHorizonMs"/> 假装）。
    /// 目标长度至少 <see cref="Count"/>；多出来的部分不写。
    /// </summary>
    /// <param name="roll">要估的节点（根节点 `NowMs = 0`，子节点已经推进过）。</param>
    /// <param name="frame">决策帧事实（`ElapsedMs` / 目标数 / 药水 / 敌对单位数）。</param>
    /// <param name="fightEndElapsedMs">绝对战斗结束时刻；≤ 0 = 不知道。</param>
    /// <param name="destination">目标缓冲（长度 ≥ <see cref="Count"/>）。</param>
    public static void Fill(
        in BardRollout roll,
        in BardState frame,
        long fightEndElapsedMs,
        Span<float> destination)
    {
        if (destination.Length < Count)
        {
            throw new ArgumentException(
                $"Feature buffer needs {Count} slots, got {destination.Length}.", nameof(destination));
        }

        var elapsedMs = frame.ElapsedMs + roll.NowMs;
        var known = fightEndElapsedMs > 0;
        var endMs = known ? fightEndElapsedMs : frame.ElapsedMs + NominalHorizonMs;
        var remainingMs = Math.Max(0L, endMs - elapsedMs);
        var (partyBuffActive, nextPartyBuffMs) = BardRolloutRules.PartyBuffPhase(elapsedMs);
        var caustic = Math.Max(0L, roll.CausticRemainingMs);
        var storm = Math.Max(0L, roll.StormRemainingMs);
        var offCaustic = Math.Max(0L, roll.OffCausticRemainingMs);
        var offStorm = Math.Max(0L, roll.OffStormRemainingMs);

        destination[0] = 1f;
        destination[1] = Ratio(roll.SoulVoice, BardRollout.MaxSoulVoice);
        // 诗心的分母固定 3（放浪神的上限）：军神的 4 层会让比例 > 1，那正是"军神层唱不了完美音调"
        // 这条事实该被看见的地方；上限本身另有一列。
        destination[2] = Ratio(roll.Repertoire, 3);
        destination[3] = Ratio(roll.MaxRepertoire, 4);
        destination[4] = Ratio(roll.CodaCount, BardRollout.MaxCodaCount);
        destination[5] = roll.Song == BardSong.WanderersMinuet ? 1f : 0f;
        destination[6] = roll.Song == BardSong.MagesBallad ? 1f : 0f;
        destination[7] = roll.Song == BardSong.ArmysPaeon ? 1f : 0f;
        destination[8] = roll.Song == BardSong.None ? 1f : 0f;
        destination[9] = MillisOf(roll.SongRemainingMs, BardRolloutRules.SongDurationMs);
        destination[10] = MillisOf(caustic, BardRollout.DotDurationMs);
        destination[11] = MillisOf(storm, BardRollout.DotDurationMs);
        destination[12] = caustic > 0 && storm > 0 ? 1f : 0f;
        destination[13] = caustic == 0 && storm == 0 ? 1f : 0f;
        destination[14] = MillisOf(offCaustic, BardRollout.DotDurationMs);
        destination[15] = MillisOf(offStorm, BardRollout.DotDurationMs);
        // 快照倍率是"身上那条 DoT 被哪份增伤锁住"，1.0 = 白板；减 1 后是"高出白板多少"的 O(0.1) 量。
        destination[16] = ClampUnit(roll.CausticSnapshotMultiplier - 1f);
        destination[17] = ClampUnit(roll.StormSnapshotMultiplier - 1f);
        destination[18] = roll.BlastReadyRemainingMs > 0 ? 1f : 0f;
        // 80 点是绝峰箭 + 爆破箭那一档（见 `BardSequenceValuation.ApexArrowDue`）；100 点溢出另算。
        destination[19] = Clamp01((roll.SoulVoice - BardRollout.BlastArrowSoulVoiceThreshold) / 20f);
        destination[20] = MillisOf(Math.Max(0L, roll.HawksEyeRemainingMs), BardRolloutRules.HawksEyeDurationMs);
        destination[21] = MillisOf(Math.Max(0L, roll.BarrageRemainingMs), BardRolloutRules.BarrageDurationMs);
        destination[22] = MillisOf(Math.Max(0L, roll.ResonantReadyRemainingMs), BardRolloutRules.ResonantReadyDurationMs);
        destination[23] = MillisOf(Math.Max(0L, roll.EncoreReadyRemainingMs), BardRolloutRules.EncoreReadyDurationMs);
        destination[24] = Ratio(roll.EncoreStacks, BardRollout.MaxCodaCount);
        destination[25] = MillisOf(Math.Max(0L, roll.RagingRemainingMs), BardRolloutRules.BurstBuffDurationMs);
        destination[26] = MillisOf(Math.Max(0L, roll.BattleVoiceRemainingMs), BardRolloutRules.BurstBuffDurationMs);
        destination[27] = MillisOf(Math.Max(0L, roll.RadiantFinaleRemainingMs), BardRolloutRules.BurstBuffDurationMs);
        destination[28] = Ratio(roll.RadiantFinaleStacks, BardRollout.MaxCodaCount);
        destination[29] = partyBuffActive ? 1f : 0f;
        destination[30] = MillisOf(Math.Max(0L, nextPartyBuffMs), BardObservation.PartyBuffCycleMs);
        destination[31] = MillisOf(Math.Max(0L, roll.MuseRemainingMs), 10_000L);
        destination[32] = Ratio(roll.MuseStacks, 4);
        // GCD 是共享复唱组，所有 GCD 条目同值；读爆发射击那一格即可（O(1)，不遍历 catalog）。
        var gcdRemaining = roll.RecastRemainingMs is { } recasts
            ? Math.Max(0f, recasts[(int)BardAction.BurstShot])
            : 0f;
        destination[33] = MillisOf((long)gcdRemaining, BardRollout.GcdSlotMs);
        destination[34] = MillisOf(roll.MsToNextDotTick(), BardRollout.DotTickMs);
        destination[35] = MillisOf(Math.Clamp(roll.SongElapsedMs, 0L, BardRolloutRules.SongDurationMs),
            BardRolloutRules.SongDurationMs);
        destination[36] = Ratio(roll.ProcTickPhase, BardRolloutRules.ProcCycleLength);
        destination[37] = MillisOf(Math.Max(0L, elapsedMs), 600_000L);
        destination[38] = MillisOf(remainingMs, 600_000L);
        destination[39] = known ? 1f : 0f;
        // 寿命 -1 = 未知：当前目标按"满"处理（与 TerminalStock 同一条保守口径），副焦点按 0（没有焦点
        // 与"还有很久"必须分开，否则单目标场上会凭空多出两条满覆盖 DoT）。
        destination[40] = roll.TargetRemainingLifeMs < 0 ? 1f : MillisOf(roll.TargetRemainingLifeMs, BardRollout.DotDurationMs);
        destination[41] = roll.OffTargetRemainingLifeMs < 0 ? 0f : MillisOf(roll.OffTargetRemainingLifeMs, BardRollout.DotDurationMs);
        destination[42] = Ratio(Math.Clamp(frame.HostileCount, 0, 3), 3);
        destination[43] = frame.HasPotionBuff ? 1f : 0f;
    }

    // 比例量：分母固定、钳在 [0, 1]（负输入只可能来自损坏的读数，按 0 处理）。
    private static float Ratio(int value, int denominator) =>
        denominator <= 0 ? 0f : Math.Clamp(value / (float)denominator, 0f, 1f);

    // 剩余时长 / 满时长，钳在 [0, 1]。
    private static float MillisOf(long value, long denominator) =>
        denominator <= 0 ? 0f : Math.Clamp(value / (float)denominator, 0f, 1f);

    private static float Clamp01(float value) => float.IsFinite(value) ? Math.Clamp(value, 0f, 1f) : 0f;

    private static float ClampUnit(float value) => float.IsFinite(value) ? Math.Clamp(value, -1f, 1f) : 0f;
}
