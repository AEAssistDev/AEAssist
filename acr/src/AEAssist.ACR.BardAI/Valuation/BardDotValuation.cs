using AEAssist4.JobPack.Bard;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// DoT 刷新的纯函数定价。两条通道：**等价威力**（折回当前倍率下可比的一发 GCD，观测定价用它）与
/// **边际伤害**（威力 × 倍率，等价于世界 `RemainingDotExpectedDamage` 的增量）。
/// 口径记 <c>M</c> = 此刻增伤倍率、<c>M_old</c> = 身上那条 DoT 被快照时的倍率、<c>n</c> = 还剩几跳、
/// <c>H = min(15, 目标还能活到的跳数)</c>；不刷新时未来 45 秒是「n 跳按 M_old + (H − n) 跳按 1」，
/// 刷新后是「H 跳按 M」。
/// DoT 在施加/刷新那一刻锁住倍率，所以刷新只改这 H 跳按哪份倍率结算，不增加总跳数。
/// 某条 DoT 不在（剩余 0）按「重新铺」处理、不计刷新收益：铺它的是烈毒咬箭/狂风蚀箭自己，不是伶牙俐齿。
/// </summary>
public static class BardDotValuation
{
    /// <summary>DoT 一跳的间隔（毫秒）：世界与真机同一份全局节拍。</summary>
    public const long DotTickMs = BardJobFacts.DotTickMs;

    /// <summary>一条 DoT 的完整时长（毫秒）：45 秒 = 15 跳。</summary>
    public const long DotDurationMs = BardJobFacts.DotDurationMs;

    public const int DotFullTicks = BardJobFacts.DotFullTicks;

    /// <summary>烈毒咬箭的单跳威力（与技能表同口径）。</summary>
    public const float CausticTickPotency = BardJobFacts.CausticTickPotency;

    public const float StormTickPotency = BardJobFacts.StormTickPotency;

    /// <summary>伶牙俐齿本体的直接威力（catalog 的 `BasePotency`）。</summary>
    public const float IronJawsBasePotency = BardJobFacts.IronJawsBasePotency;

    /// <summary>
    /// 倍率比判据：`M / M_old &gt; 1.216` 才值得花一个 GCD 刷新。解自火力账（`M_old = 1` 时 n 约掉，
    /// 两条 DoT 满覆盖 675 威力）：伶牙俐齿整发 = `100 + 675 × (1 − 1/ratio)`，与 220 的爆发射击打平需要
    /// `675 × (1 − 1/ratio) &gt; 120`，即 `ratio &gt; 675 / 555 ≈ 1.2162`。不是可调项，只服务判定式与单测。
    /// </summary>
    public const float RefreshRatioThreshold = 1.216f;

    /// <summary>
    /// 这条 DoT 还剩几跳：按一跳间隔**向上取整**（剩 1 ms 也算还有一跳要结算），夹到 0..<paramref name="maxTicks"/>；
    /// 剩余 0 返回 0，超过满覆盖（重拍当帧读数可能略多于 45 秒）按满跳计。
    /// </summary>
    /// <param name="remainingMs">DoT 剩余毫秒（`BardState.CausticRemainingMs` 一类）。</param>
    /// <param name="maxTicks">目标实际能活到的跳数（默认 15）；寿命更短时用它剪。</param>
    public static int TicksLeft(long remainingMs, int maxTicks = DotFullTicks)
    {
        if (remainingMs <= 0 || maxTicks <= 0)
            return 0;
        var ticks = (remainingMs + DotTickMs - 1) / DotTickMs;
        return (int)Math.Clamp(ticks, 0, Math.Clamp(maxTicks, 0, DotFullTicks));
    }

    /// <summary>
    /// 刷新带来的增量等价威力（不含伶牙俐齿本体那一发），逐条在场的 DoT 算
    /// `单跳 × [H·M − n·M_old − (H − n)] / M`。每条**夹到不为负**：比到 1 以下时这一发只是白刷，
    /// 而动作特征直接拿它除以 100，负数会污染特征。
    /// </summary>
    /// <param name="causticTicks">烈毒咬箭剩余跳数（0 = 不在）。</param>
    /// <param name="stormTicks">狂风蚀箭剩余跳数（0 = 不在）。</param>
    /// <param name="mNow">此刻的增伤倍率（`BardDamageModel.CurrentMultiplier`）。</param>
    /// <param name="mCausticOld">烈毒咬箭身上那份快照的倍率（从未观察到按 1.0）。</param>
    /// <param name="mStormOld">狂风蚀箭身上那份快照的倍率（从未观察到按 1.0）。</param>
    public static float RefreshGainPotency(
        int causticTicks, int stormTicks, float mNow, float mCausticOld, float mStormOld,
        int maxTicks = DotFullTicks)
    {
        // 倍率读不到/非有限值一律当「没有增伤」：宁可判成不赚，也不拿 NaN 去比较。
        if (!float.IsFinite(mNow) || mNow <= 0f)
            return 0f;
        return Gain(causticTicks, CausticTickPotency, mNow, mCausticOld, maxTicks)
               + Gain(stormTicks, StormTickPotency, mNow, mStormOld, maxTicks);
    }

    /// <summary>
    /// 伶牙俐齿这一发的等价威力（本体 100 + <see cref="RefreshGainPotency"/>），与 220 的爆发射击同一尺度。
    /// 倍率恒 1 时恰为 100：刷新不带来增量。
    /// </summary>
    public static float RefreshEquivalentPotency(
        int causticTicks, int stormTicks, float mNow, float mCausticOld, float mStormOld,
        int maxTicks = DotFullTicks) =>
        IronJawsBasePotency
        + RefreshGainPotency(causticTicks, stormTicks, mNow, mCausticOld, mStormOld, maxTicks);

    /// <summary>
    /// 刷新这两条 DoT 的**边际伤害**（威力 × 倍率）：`Σ 单跳威力 × (H·M_now − n·M_old)`，
    /// 即世界在一次刷新后 `RemainingDotExpectedDamage` 的变化；与等价口径只差「不除 M、不减 (H − n) 基线」。
    /// **不夹到 0**：`M_old &gt; M_now` 时刷新是真负收益，世界同样给负的存量差，夹掉就丢了这条事实。
    /// 不在场的 DoT 计 0（伶牙俐齿是 `RefreshOnly`，不铺不存在的 DoT）。`NaN` / 非正 `M_now` 返回 0。
    /// </summary>
    /// <param name="causticTicks">烈毒咬箭剩余跳数（0 = 不在场）。</param>
    /// <param name="stormTicks">狂风蚀箭剩余跳数（0 = 不在场）。</param>
    /// <param name="mNow">此刻的增伤倍率（`BardDamageModel.CurrentMultiplier`）。</param>
    /// <param name="mCausticOld">烈毒咬箭身上那份快照的倍率（从未观察到按 1.0）。</param>
    /// <param name="mStormOld">狂风蚀箭身上那份快照的倍率（从未观察到按 1.0）。</param>
    public static float RefreshDamageDelta(
        int causticTicks, int stormTicks, float mNow, float mCausticOld, float mStormOld,
        int maxTicks = DotFullTicks)
    {
        if (!float.IsFinite(mNow) || mNow <= 0f)
            return 0f;
        return DamageGain(causticTicks, CausticTickPotency, mNow, mCausticOld, maxTicks)
               + DamageGain(stormTicks, StormTickPotency, mNow, mStormOld, maxTicks);
    }

    /// <summary>单条 DoT 的刷新边际伤害（伤害单位）；语义与五参数重载逐条相同，供「只刷一条」的调用点用。</summary>
    /// <param name="ticks">这条 DoT 剩余跳数（0 = 不在场，计 0）。</param>
    /// <param name="tickPotency">这条 DoT 的单跳威力（烈毒咬箭 20 / 狂风蚀箭 25）。</param>
    /// <param name="mOld">这条 DoT 身上那份快照的倍率。</param>
    public static float RefreshDamageDelta(
        int ticks, float tickPotency, float mNow, float mOld, int maxTicks = DotFullTicks)
    {
        if (!float.IsFinite(mNow) || mNow <= 0f)
            return 0f;
        return DamageGain(ticks, tickPotency, mNow, mOld, maxTicks);
    }

    /// <summary>
    /// 此刻刷这条 DoT 值不值：只看倍率比（`M_now / M_old &gt; threshold`）。`M_old = 1` 时剩余跳数被约掉，
    /// 所以 `n` 不在这里；`M_old &gt; 1` 时 `n` 仍有二阶影响，那条路径由
    /// <see cref="RefreshEquivalentPotency"/> 精确表达（这里给的是可读的闭式判据）。
    /// </summary>
    /// <param name="threshold">判定阈值；默认 <see cref="RefreshRatioThreshold"/>。</param>
    public static bool ShouldRefresh(float mNow, float mOld, float threshold = RefreshRatioThreshold) =>
        float.IsFinite(mNow) && mNow > 0f && mNow / SnapshotOrOne(mOld) > threshold;

    private static float SnapshotOrOne(float mOld) => float.IsFinite(mOld) && mOld > 0f ? mOld : 1f;

    // 单条 DoT 的等价增量：单跳威力 × [H·M − n·M_old − (H − n)] / M，逐条用各自的单跳威力（20 / 25）。
    private static float Gain(int ticks, float tickPotency, float mNow, float mOld, int maxTicks)
    {
        if (ticks <= 0)
            return 0f;
        var full = Math.Clamp(maxTicks, 0, DotFullTicks);
        if (full == 0)
            return 0f;
        var clamped = Math.Clamp(ticks, 0, full);
        var snapshot = SnapshotOrOne(mOld);
        var numerator = (full * mNow) - (clamped * snapshot) - (full - clamped);
        return Math.Max(0f, tickPotency * numerator / mNow);
    }

    // 单条 DoT 的边际伤害：单跳威力 × (H·M_now − n·M_old)。与 Gain 只差「不除 M、不减基线」，也不夹 0。
    private static float DamageGain(int ticks, float tickPotency, float mNow, float mOld, int maxTicks)
    {
        if (ticks <= 0)
            return 0f;
        var full = Math.Clamp(maxTicks, 0, DotFullTicks);
        if (full == 0)
            return 0f;
        var clamped = Math.Clamp(ticks, 0, full);
        return tickPotency * ((full * mNow) - (clamped * SnapshotOrOne(mOld)));
    }
}
