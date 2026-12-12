namespace AEAssist4.Jobs;

/// <summary>模拟时间与复唱口径的职业中立默认常量，各职业定义按需覆写。</summary>
public static class SimulatedActionTiming
{
    /// <summary>GCD 复唱组 0 基下标（对应 <c>MemApiAction.GcdCooldownGroup</c> 的 1 基组号 58 减 1），共组动作共享复唱计时。</summary>
    public const ushort GcdRecastGroup = 57;

    /// <summary>GCD 基准复唱时长（毫秒）；实际技能速度缩放由 <see cref="GcdMsForSkillSpeed"/> 覆盖。</summary>
    public const float GcdRecastMs = 2_500f;

    /// <summary>oGCD 默认复唱时长（毫秒，保守占位值）。</summary>
    public const float OgcdRecastMs = 60_000f;
    /// <summary>道具/药水默认复唱时长（毫秒，保守占位值）。</summary>
    public const float ItemRecastMs = 30_000f;

    /// <summary>动作默认动画锁（毫秒）：0.6s 建模档位（调度器 <c>WeaveLockBudgetMs</c> 为独立宿主常量）。</summary>
    public const float DefaultAnimationLockMs = 600f;

    /// <summary>DoT 默认跳动间隔（毫秒）。</summary>
    public const long DefaultDotTickMs = 3_000;

    /// <summary>满级（100 级）速度公式基准参数（BaseSub=420、Div=2780；1162 技速下实测 GCD 2415ms）。</summary>
    public const uint Level100BaseSkillSpeed = 420;
    private const int Level100SpeedDivisor = 2_780;

    /// <summary>按满级技能速度算 GCD 基准时长（毫秒）。<paramref name="skillSpeed"/> 是面板总值，不是加成。</summary>
    public static float GcdMsForSkillSpeed(uint skillSpeed) => SpeedScaledMs(GcdRecastMs, skillSpeed);

    /// <summary>按满级咏唱速度缩放一个读条时长（毫秒）。</summary>
    public static float CastMsForSpellSpeed(float baseCastMs, uint spellSpeed) => SpeedScaledMs(baseCastMs, spellSpeed);

    /// <summary>满级速度公式的公共部分：`base * (1000 + ceil(130*(420-speed)/2780)) / 1000`，向下取整到毫秒。</summary>
    public static float SpeedScaledMs(float baseMs, uint speed)
    {
        var delta = (int)Math.Ceiling(130.0 * (Level100BaseSkillSpeed - (double)speed) / Level100SpeedDivisor);
        return MathF.Floor(baseMs * (1000 + delta) / 1000f);
    }
}
