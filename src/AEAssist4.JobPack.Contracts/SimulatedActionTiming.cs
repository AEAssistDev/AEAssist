namespace AEAssist4.JobPack;

// 时间与复唱口径的职业中立常量：模拟世界与各职业包共用同一份默认值，职业包要覆盖就自己声明。
// 这里只放"所有职业都成立"的约定值，不放任何职业的数值。
public static class SimulatedActionTiming
{
    // GCD 复唱组下标。真机上 `MemApiAction.GcdCooldownGroup = 58` 是 Action 表的 1 基组号，
    // 而 `GetRecastGroup`/`GetRecastGroupDetail` 收的是 0 基下标，所以这个常量是 58 - 1
    // （`Framework/MemApi/MemApiAction.cs:18`、`:86`）。同组的动作共用复唱计时——这是"打完一个 GCD
    // 别的 GCD 也进 CD"这条规则在模拟环境里的唯一落点，别给每个 GCD 各发一个组。
    public const ushort GcdRecastGroup = 57;

    // GCD 单次复唱时长（毫秒）。真机上它由技能速度与动作本身共同决定；模拟环境里没有那份数据，
    // 所以按 2.5 秒这个通用值声明，要验"急速下 GCD 变短"的场景用 `GcdMsForSkillSpeed` 覆盖。
    public const float GcdRecastMs = 2_500f;

    // oGCD 与道具的复唱时长（毫秒）：模拟环境沿用的保守占位值，不是从游戏数据抄的。
    // 仓库里没有数据源（Action 表要经 `IDataManager`，是物理墙），职业包可以按自己的表覆盖。
    public const float OgcdRecastMs = 60_000f;
    public const float ItemRecastMs = 30_000f;

    // 动作的默认动画锁（毫秒）：这是"0.6s 这一档"的建模档位，不是逐动作实测值。
    // 真机 ActionManager.AnimationLock 由 MemApiAction 按秒读回、峰值 589~593ms、锁非零跨度 607~720ms，
    // 19 个诗人动作之间看不出差异（134 条 WORLD lock 采样，见 docs/combat-routine-release-baseline.md「动画锁读数」）。
    // 调度器的 WeaveLockBudgetMs = 600 是独立的宿主常量；改本值不会改真机读数，只会翻动作表指纹与重签 profile。
    public const float DefaultAnimationLockMs = 600f;

    // DoT 的默认跳动间隔（毫秒）：所有职业的 DoT 都以 3 秒一跳为基准，职业包要改就显式覆盖。
    public const long DefaultDotTickMs = 3_000;

    // 满级（100）的等级修正：BaseSub=420、Div=2780。真机 1162 技能速度下实测 GCD 2415ms，
    // 与这条公式一致（130*(420-1162)/2780 = -34.7 → 向上取整 -34 → 2500*966/1000 = 2415）。
    // 只对满级成立；低等级没有同一组等级修正，别拿它做跨等级断言。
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
