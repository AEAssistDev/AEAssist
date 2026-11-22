using AEAssist4.CombatRoutine.Ai.Planning;
using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Runtime;

/// <summary>
/// "队伍支援窗开在哪一拍"的**唯一换算处**：起手 GCD 数 → 窗口起点（毫秒）→ 三处共用那一份数。
///
/// <para>
/// 起点同时喂三处：观测层的相位（<see cref="BardObservation.PartyWindowStartMs"/>）、排班锚点
/// （<c>BardScheduler.PartyWindowStartMs</c>）与估值模板（<see cref="PlanPartyProfile"/>）。
/// 三处各算一遍的失效方式是"只错一处"——症状是爆发窗差半拍、读数上看不出来；所以换算式只写在这里。
/// </para>
/// <para>
/// **契约冻结的那份模板不许改**（<see cref="PlanPartyProfile.Baseline"/> 的 5 秒起点是合同的一部分），
/// 所以"这一把的窗口"是这里按起点派生出来的一份新模板，走 <see cref="PlanPartyProfile.Create"/>
/// 的同一条路（同样算内容哈希，不是绕过校验的野值）。
/// </para>
/// <para>
/// **公开**是因为训练器也用它：世界侧的支援窗要按同一个数平移，而训练器看不到包内类型。
/// </para>
/// </summary>
public static class BardPartyWindow
{
    /// <summary>起手 GCD 数的默认档位：3 发 GCD ⇒ 第 7.5 秒进窗。</summary>
    public const byte DefaultBurstStartGcd = 3;

    /// <summary>允许的档位下限：2 发 = 5 秒，正好是契约基线的那一档。</summary>
    public const byte MinBurstStartGcd = 2;

    /// <summary>允许的档位上限：4 发 = 10 秒。</summary>
    public const byte MaxBurstStartGcd = 4;

    /// <summary>把任意读数夹到允许的档位（设置项是浮点、训练器的 0 表示"没给"）。</summary>
    public static byte ClampBurstStartGcd(long burstStartGcd) =>
        (byte)Math.Clamp(burstStartGcd, MinBurstStartGcd, MaxBurstStartGcd);

    /// <summary>窗口起点（毫秒）= 起手 GCD 数 × GCD 槽长；长度仍是观测层的 20 秒。</summary>
    public static long StartMsFor(long burstStartGcd) =>
        ClampBurstStartGcd(burstStartGcd) * BardJobFacts.GcdSlotMs;

    /// <summary>把起点夹进"窗口不会被周期截断"的范围。</summary>
    public static long ClampStartMs(long startMs) =>
        Math.Clamp(startMs, 0, BardObservation.MaxPartyWindowStartMs);

    /// <summary>
    /// 按窗口起点派生估值模板：只挪支援窗，周期／长度／系数／DPS 全是契约基线的值。
    /// </summary>
    public static PlanPartyProfile ProfileFor(long startMs)
    {
        var start = ClampStartMs(startMs);
        return PlanPartyProfile.Create(
            version: 1,
            dpsRatio: 3f,
            referencePlayerDps: 210f,
            cycleMs: PlanPartyProfile.BaselineCycleMs,
            supportStartMs: start,
            supportEndMs: start + BardObservation.PartyBuffDurationMs,
            playerDamageFactor: PlanPartyProfile.BaselinePlayerDamageFactor);
    }
}
