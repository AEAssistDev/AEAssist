using AEAssist.ACR.BardAI.Bard;
using AEAssist4.CombatRoutine.Ai;

using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Valuation;

/// <summary>
/// DoT 刷新（伶牙俐齿）的**纯函数**定价。全部折成"当前倍率下的等价威力"，这样才能与其它 GCD 的
/// `BasePotency`（填充 220、烈毒咬箭 150、狂风蚀箭 100）直接比大小。
/// 口径：记 <c>M</c> = 此刻的增伤倍率、
/// <c>M_old</c> = 身上那条 DoT 被快照时的倍率、<c>n</c> = 它还剩几跳；不刷新时未来 45 秒是
/// 「n 跳 × 单跳威力 × M_old + (15 − n) 跳 × 单跳威力 × 1」（先吃完旧快照，到期后按基准倍率重挂），
/// 刷新后是「15 跳 × 单跳威力 × M」。差额折回当前倍率：
/// <code>
/// ΔDoT = Σ_每条在场的 DoT  单跳威力 × [15 × M − n × M_old − (15 − n)] / M
/// </code>
/// 于是"赚不赚只看倍率比"：`M_old = 1` 时 `n` 会被约掉（见 <see cref="ShouldRefresh"/>），这也是
/// "刷新不增加总跳数"的算术表达——满覆盖率下它只改这 15 跳按哪份倍率结算。某条 DoT 不在（剩余 0）时
/// 按"重新铺"处理、**不计刷新收益**：补它的是烈毒咬箭/狂风蚀箭自己（450 / 475），不是伶牙俐齿。
/// </summary>
public static class BardDotValuation
{
    /// <summary>DoT 一跳的间隔（毫秒）：世界与真机同一份全局节拍，与 `BardPolicy.DotTickMs` 同值。</summary>
    public const long DotTickMs = BardJobFacts.DotTickMs;

    /// <summary>一条 DoT 的完整时长（毫秒）：45 秒 = 15 跳。</summary>
    public const long DotDurationMs = BardJobFacts.DotDurationMs;

    public const int DotFullTicks = BardJobFacts.DotFullTicks;

    /// <summary>烈毒咬箭的单跳威力（`BardObservation` 的估值表与技能表同口径）。</summary>
    public const float CausticTickPotency = BardJobFacts.CausticTickPotency;

    public const float StormTickPotency = BardJobFacts.StormTickPotency;

    /// <summary>伶牙俐齿本体的直接威力（catalog 的 `BasePotency`）。</summary>
    public const float IronJawsBasePotency = BardJobFacts.IronJawsBasePotency;

    /// <summary>
    /// 倍率比的判定阈值：`M / M_old &gt; 1.216` 才值得为刷新花掉一个 GCD。
    /// 它是**从火力账解出来的，不是拍的**：伶牙俐齿整发 = `100 + 675 × (1 − M_old/M)`（`M_old = 1` 时
    /// `n` 约掉，675 = 45 × 15），要和 220 的爆发射击打平需要 `675 × (1 − M_old/M) &gt; 120`，
    /// 即 `M / M_old &gt; 675 / 555 ≈ 1.2162`。
    /// **它不在权重里**：`BardValuation` 槽 0 仍是 `DotRefreshWindowMs`，本常量只服务这里的判定式与单测。
    /// </summary>
    public const float RefreshRatioThreshold = 1.216f;

    /// <summary>
    /// 这条 DoT 还剩几跳：按 3 秒一跳**向上取整**，夹到 0..15。剩余 0（不在）返回 0；
    /// 剩余超过满覆盖（重拍当帧可能略多于 45 秒的读数）按 15 计。
    /// </summary>
    /// <param name="remainingMs">DoT 剩余毫秒（`BardState.CausticRemainingMs` 一类）。</param>
    /// <param name="maxTicks">目标实际能活到的跳数（默认 15）；寿命更短时用它剪。</param>
    public static int TicksLeft(long remainingMs, int maxTicks = DotFullTicks)
    {
        if (remainingMs <= 0 || maxTicks <= 0)
            return 0;
        // 向上取整：剩 1 ms 也算"还有一跳要结算"，与世界的跳数计时同向。
        var ticks = (remainingMs + DotTickMs - 1) / DotTickMs;
        return (int)Math.Clamp(ticks, 0, Math.Clamp(maxTicks, 0, DotFullTicks));
    }

    /// <summary>
    /// 刷新带来的**增量**等价威力（不含伶牙俐齿本体那一发）：逐条在场的 DoT 按各自的单跳威力算
    /// `单跳 × [H × M − n × M_old − (H − n)] / M`（`H = min(15, 目标预计剩余跳数)`），不在的 DoT 记 0。
    /// 每条 DoT 的增量**不为负**（`max(0, …)`）：倍率比掉到 1 以下时这一发只是"白刷"，夹 0 也不让某个
    /// 动作的 `Potency` 变成负数（动作特征 1 直接拿它除以 100）。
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
        // 倍率读不到/非有限值一律当"没有增伤"：宁可判成不赚，也不要拿 NaN 去比较。
        if (!float.IsFinite(mNow) || mNow <= 0f)
            return 0f;
        return Gain(causticTicks, CausticTickPotency, mNow, mCausticOld, maxTicks)
               + Gain(stormTicks, StormTickPotency, mNow, mStormOld, maxTicks);
    }

    /// <summary>
    /// 伶牙俐齿这一发的**等价威力**（本体 100 + <see cref="RefreshGainPotency"/>），与 220 的爆发射击
    /// 同一个尺度。倍率恒 1（`M = M_old = 1`）时恰为 100——刷新不带来增量。
    /// </summary>
    public static float RefreshEquivalentPotency(
        int causticTicks, int stormTicks, float mNow, float mCausticOld, float mStormOld,
        int maxTicks = DotFullTicks) =>
        IronJawsBasePotency
        + RefreshGainPotency(causticTicks, stormTicks, mNow, mCausticOld, mStormOld, maxTicks);

    // ── 伤害单位通道（模型臂）───────────────────────────────────────────────
    //
    // 上面那一套是**等价威力**口径，含一项"到期后按基准倍率 1.0 重挂"的反事实基线
    // `−(15 − n) × 单跳威力`。伤害模型要的是**边际伤害**（世界 `RemainingDotExpectedDamage` 的增量，
    // 见 `test/AEAssist4.Simulation/SimulatedCombatWorld.Damage.cs:82`），它不含那条基线。两者的关系：
    //
    //     边际伤害 = M_now × Δ等价威力 + (15 − n) × 单跳威力
    //
    // 因为 M·Δ = 单跳威力 × [15·M − n·M_old − (15 − n)]，加上 (15 − n)·单跳威力 正好是
    // 单跳威力 × [15·M − n·M_old]。**符号是加**——基线项是被等价口径**扣掉**的，折回伤害时要加回来。
    // 上面三个函数保持等价威力口径不变：观测定价与它们的单测都钉着这条通道。

    /// <summary>
    /// 这条 DoT 还剩几跳，**按世界的口径**（伤害通道用）：`floor(remaining / 3000)` 夹到 0..15。
    /// 与 <see cref="TicksLeft"/> 的 `ceil` 差一跳，差别来自**世界 DoT 跳数的相位**：世界的跳数走目标身上
    /// 一条全局 3 秒时钟（`SimulatedCombatWorld.Damage.cs:108` 的 `DotTicksLeft`），所以"还剩几跳"取决于
    /// `remaining` 落在两个整秒之间的哪里，而这一点模型**观测不到**（`BardState` 里没有相位）。`ceil` 与
    /// `floor` 正是相位不确定区间的两个端点：`ceil` 是上界（W1 等价威力口径，宁可贵一点、倾向刷新）；
    /// 本函数是下界，也**恰好是相位 0 时世界的规则**，所以伤害通道用它——一致性测试把世界相位钉在 0，
    /// 这一项逐位可对账。真实相位下最多差 1 跳（一条 DoT 满覆盖的 1/15），这是已知残差。
    /// </summary>
    public static int TicksLeftForDamage(long remainingMs, int maxTicks = DotFullTicks)
    {
        if (remainingMs <= 0 || maxTicks <= 0)
            return 0;
        return (int)Math.Clamp(remainingMs / DotTickMs, 0, Math.Clamp(maxTicks, 0, DotFullTicks));
    }

    /// <summary>
    /// 刷新这两条 DoT 带来的**边际伤害**（伤害单位 = 威力 × 增伤倍率）：
    /// <code>
    /// Δ = Σ_在场的 DoT  单跳威力 × (15 × M_now − n × M_old)
    /// </code>
    /// 这就是世界在一次刷新之后 `RemainingDotExpectedDamage` 的变化。**不在场的 DoT 计 0**——伶牙俐齿是
    /// `RefreshOnly`（`SimulatedActionSpec.cs:246-251`），不铺不存在的 DoT。
    /// **不夹到 0**：`M_old &gt; M_now` 时刷新是**负收益**，世界同样给出负的存量差；夹 0 会让"往低倍率里
    /// 重拍快照"这件真事在模型里消失（等价威力口径夹 0 是为了不让动作特征变成负数，另一个用途）。
    /// `NaN` / 非正的 `M_now` 一律返回 0。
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

    /// <summary>
    /// 单条 DoT 的刷新边际伤害（伤害单位）；语义与五参数重载逐条相同，供"只刷一条"的调用点用。
    /// </summary>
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
    /// 判定式：此刻刷这条 DoT 值不值。**只看倍率比**（`M_now / M_old &gt; threshold`）——`M_old = 1` 时
    /// 剩余跳数会被约掉，所以 `n` 不在这里；`M_old &gt; 1` 时 `n` 仍有二阶影响，
    /// 那条路径由 <see cref="RefreshEquivalentPotency"/> 精确表达（这里给的是可读的闭式判据）。
    /// </summary>
    /// <param name="threshold">判定阈值；默认 <see cref="RefreshRatioThreshold"/>。</param>
    public static bool ShouldRefresh(float mNow, float mOld, float threshold = RefreshRatioThreshold) =>
        float.IsFinite(mNow) && mNow > 0f && mNow / SnapshotOrOne(mOld) > threshold;

    private static float SnapshotOrOne(float mOld) => float.IsFinite(mOld) && mOld > 0f ? mOld : 1f;

    // 单条 DoT 的增量：单跳威力 × [15M − n·M_old − (15 − n)] / M，逐条用**各自**的单跳威力
    // （20 / 25）；两条都在且 n 相同时合起来正是计划里那个 "45 × […]"。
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

    // 单条 DoT 的**边际伤害**：单跳威力 × (15·M_now − n·M_old)。与 `Gain` 只差"不除 M、不减 (15 − n)
    // 基线"，于是正好等于世界 `RemainingDotExpectedDamage` 一次刷新后的变化；也不夹 0。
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

