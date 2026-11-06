using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist4.BardAI.Trainer.Learned;

/// <summary>
/// 学习策略（计划 §2、§4 D1–D3）的 DoT 账本特征：纯函数，不读世界、不进生产路径。
/// 伤害口径直接复用 <see cref="BardDotValuation"/>（已被单测钉住），这里只补"有效跳数"与闭式阈值。
/// </summary>
public static class LearnedDotFeatures
{
    /// <summary>一跳间隔（毫秒），与世界全局 3 秒节拍同值。</summary>
    public const long TickMs = BardDotValuation.DotTickMs;

    /// <summary>满跳数（45 秒 = 15 跳）。</summary>
    public const int FullTicks = BardDotValuation.DotFullTicks;

    /// <summary>
    /// 有效跳数（D3）：目标可选中且存活期间内、按世界相位 0 会结算的跳数。
    /// 取 <c>floor(min(剩余, 存活) / 3000)</c>，夹到 0..15。存活为 0 或以下即 0 跳。
    /// </summary>
    /// <param name="remainingMs">DoT 剩余毫秒。</param>
    /// <param name="aliveMs">目标预计可选中且存活的毫秒（无限存活传 <see cref="long.MaxValue"/>）。</param>
    public static int EffectiveTicks(long remainingMs, long aliveMs)
    {
        if (remainingMs <= 0 || aliveMs <= 0)
            return 0;
        var span = Math.Min(remainingMs, aliveMs);
        return (int)Math.Clamp(span / TickMs, 0, FullTicks);
    }

    /// <summary>
    /// 等价威力阈值 M*：两条 DoT（单跳威力合计 45）同跳数 <paramref name="ticks"/>、同快照倍率
    /// <paramref name="mOld"/> 时，刷新使伶牙俐齿等价威力**超过** 220（爆发射击）的最小当前倍率。
    /// 推导：100 + 45 × (15M − n·M_old − (15 − n)) / M &gt; 220 ⇔ M &gt; 3 × (15 + n·(M_old − 1)) / 37。
    /// M_old = 1 时 n 约掉，即 <see cref="BardDotValuation.RefreshRatioThreshold"/> = 45/37 ≈ 1.2162。
    /// 仅在两条 DoT 都在、且跳数与快照倍率相同时成立（与 <see cref="BardDotValuation.RefreshGainPotency"/> 同口径）。
    /// </summary>
    public static float RefreshThresholdAgainstFiller(int ticks, float mOld)
    {
        var n = Math.Clamp(ticks, 0, FullTicks);
        var snapshot = float.IsFinite(mOld) && mOld > 0f ? mOld : 1f;
        return 3f * (FullTicks + n * (snapshot - 1f)) / 37f;
    }
}

