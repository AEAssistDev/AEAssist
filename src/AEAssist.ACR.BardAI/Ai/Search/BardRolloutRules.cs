using AEAssist.ACR.Shared;
using AEAssist4.CombatRoutine.Contracts;
namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// `BardRollout` 的**纯规则面**（T4c，2026-10-25）：四项能力
/// <list type="bullet">
/// <item>**时长与节拍常量**：buff / 歌 / proc 的时长、鹰眼每第 3 发、量谱 4/5 节拍、读不到的复唱门槛；</item>
/// <item>**构造期的清洗**：复唱读数、充能上限、快照倍率；</item>
/// <item>**焦点选择**：`OtherFocus`（两个焦点对称，只回答"不是当前目标的那一个"）；</item>
/// <item>**相位与上限**：`PartyBuffPhase`、`MaxRepertoireFor`、`Decay`。</item>
/// </list>
/// 全部无副作用、不读时钟；`BardRollout` 保留同名私有成员作一行转发（或直接调用这里），
/// 行为与拆分前逐位相同（b5 等价门）。
/// </summary>
internal static class BardRolloutRules
{
    // 四个自施 buff 的时长（毫秒），全部有出处：
    //   猛者强击 125 / 战斗之声 141 / 光明神的最终乐章 2964 都是 20 秒
    //   （`SimulatedActionSpec.cs` 的 `new SimulatedAppliedStatus(125, 20_000, ...)` 等三行）。
    internal const long BurstBuffDurationMs = 20_000;

    // 一首歌的时长：45 秒（`SetSong(BardSong.X, 45_000)`，与 `BardSongCoverage.SongDurationMs` 同源）。
    internal const long SongDurationMs = BardJobFacts.SongDurationMs;

    // 四条 proc 的时长（毫秒），出处全部在 `SimulatedActionSpec.cs`：
    //   纷乱箭 128 = 10 秒（客户端说明原文"持续时间：10秒"）；
    //   鹰眼 3861 = 30 秒、共鸣箭 3862 = 30 秒、返场余音 3863 = 30 秒（统一口径那条 30 秒）；
    //   爆破箭 2692 = 10 秒（2026-10-18 真机改的）。
    internal const long BarrageDurationMs = 10_000;
    internal const long HawksEyeDurationMs = 30_000;
    internal const long BlastReadyDurationMs = 10_000;
    internal const long ResonantReadyDurationMs = 30_000;
    internal const long EncoreReadyDurationMs = 30_000;

    // 世界自 R1.2 起按**真概率独立采样**：鹰眼 35%（重射 / 速射 20%）、诗心 80%。
    // 这里保留的是**规划侧**的确定性近似（rollout 不掷骰：搜索不该把"这一次运气好不好"
    // 当成已知信息）。两者长期均值相同、方差不同，这个差是有意的，不是没跟上。
    // 相位的错 1–4 次判定是已记录近似（`BardRollout` 的类型注释），修它属 R3.1。
    internal const byte HawksEyeEveryNthUse = 3;
    internal const byte ProcCycleLength = 5;
    internal const byte ProcSuccessesPerCycle = 4;

    // Soul Voice 特性（80 级）：每获得一层诗心 +5 灵魂之声（`BardGaugeModel.SoulVoicePerRepertoire`）。
    internal const int SoulVoicePerRepertoire = 5;

    // 绝峰箭的灵魂之声斜率（`140 + 7 × (灵魂之声 − 20)`；与 `BardSequenceSearch.SoulVoicePotencyPerPoint` 同值）。
    internal const float SoulVoicePotencyPerPoint = 7f;

    /// <summary>
    /// "这个复唱剩余不是读数"的门槛：`BardActionView.CooldownRemainingMs` 对读不到的条目给的是
    /// `long.MaxValue`（转成 float 约 9.2e18），任何真实复唱都远小于它。这种条目在本类型里
    /// **永远不会转好**（20 秒的地平线里也不该转好）。
    /// </summary>
    internal const float UnreadableCooldownMs = 1e9f;

    // 当前目标之外的另一个 focus；没有两个焦点/当前目标不是焦点返回 null。
    // 两个焦点是对称的，这里只选“不是当前目标的那一个”，不做主/副判断。
    internal static BardTarget? OtherFocus(in BardState state)
    {
        if (state.FocusTargetCount < 2)
            return null;
        if (state.FocusTargetA.IsValid && state.FocusTargetA.ObjectId == state.CurrentTarget.ObjectId
            && state.FocusTargetB.IsValid)
            return state.FocusTargetB;
        if (state.FocusTargetB.IsValid && state.FocusTargetB.ObjectId == state.CurrentTarget.ObjectId
            && state.FocusTargetA.IsValid)
            return state.FocusTargetA;
        return state.FocusTargetA.IsValid ? state.FocusTargetA : null;
    }

    // 队友给玩家的 +15 % 支援窗口：[5 000, 25 000) 每 120 秒一次。**与 `BardObservation.PartyBuffPhase`
    // 同一条相位式、同一组常量**（那三个常量是公有的，测试 `BardPartyBuffFeatureTests` 钉着它们与世界一致）；
    // 那边是 private，所以这里重写一次——两处读的是同一份事实，不是两份知识。
    internal static (bool Active, long NextMs) PartyBuffPhase(long elapsedMs)
    {
        var phase = ((elapsedMs % BardObservation.PartyBuffCycleMs) + BardObservation.PartyBuffCycleMs)
                    % BardObservation.PartyBuffCycleMs;
        var active = phase >= BardObservation.PartyBuffStartMs
                     && phase < BardObservation.PartyBuffStartMs + BardObservation.PartyBuffDurationMs;
        var next = active
            ? 0
            : (BardObservation.PartyBuffStartMs - phase + BardObservation.PartyBuffCycleMs)
              % BardObservation.PartyBuffCycleMs;
        return (active, next);
    }

    // 诗心上限按当前战歌分（世界 `BardGaugeModel.MaxRepertoireFor`：军神 4 / 放浪神 3 / 贤者 0）。
    internal static int MaxRepertoireFor(BardSong song) => song switch
    {
        BardSong.ArmysPaeon => 4,
        BardSong.WanderersMinuet => 3,
        _ => 0,
    };

    // 剩余时长递减（避免 `long` 下溢：只在真的比 dt 长时才做减法）。
    internal static long Decay(long remainingMs, long dtMs) =>
        remainingMs > dtMs ? remainingMs - dtMs : 0;

    // 充能上限：优先信帧上的读数（世界的技能表可能有不同层数），读不到退回 catalog。
    internal static byte MaxChargesOf(BardAction action, in BardActionView view)
    {
        var max = view.MaxCharges != 0 ? view.MaxCharges : BardActions.Of(action).MaxCharges;
        return max == 0 ? (byte)1 : max;
    }

    // 帧上的复唱剩余 → 表里的值：读不到按"永远不转好"，满层按 0（= 已就绪）。
    internal static float SanitizeRecast(float cooldownRemainingMs, BardAction action, byte charges)
    {
        if (!float.IsFinite(cooldownRemainingMs) || cooldownRemainingMs >= UnreadableCooldownMs)
            return UnreadableCooldownMs;
        var max = BardActions.Of(action).MaxCharges;
        if (max == 0)
            max = 1;
        if (charges >= max && (BardActions.Of(action).Tags & BardActionTag.Ogcd) != 0)
            return 0f;
        return cooldownRemainingMs > 0f ? cooldownRemainingMs : 0f;
    }

    // 快照倍率：读不到 / 没记录（≤ 0、非有限值）一律当 1.0（与 `BardDotValuation` 同一条兜底）。
    internal static float SanitizeSnapshot(float multiplier) =>
        float.IsFinite(multiplier) && multiplier > 0f ? multiplier : 1f;
}

