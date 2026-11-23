using AEAssist4.JobPack;

namespace AEAssist4.JobPack.Bard;

/// <summary>
/// 动画锁档位表：把"每个动作锁多久"做成可切换的数据档，而不是散落在动作表里的隐式默认值。
///
/// `Default` 原样返回动作表（全部 600ms、药水 1500ms），所以默认路径逐位不变；
/// `Stress` 只改 <see cref="SimulatedActionSpec.AnimationLockMs"/>，不动复唱、威力、状态与量谱效果。
/// 压力档的 500/600/700 是人为取值，不是实测值：134 条 WORLD lock 采样（19 个动作、205 秒真机）
/// 显示所有动作峰值都在 589~593ms、逐动作看不出差异，按动作分表不会改变任何判定
/// （见 docs/combat-routine-release-baseline.md「动画锁读数」）。
/// </summary>
public static class BardLockProfile
{
    /// <summary>压力档：武器技能与普通 oGCD 的动画锁。</summary>
    public const float StressWeaponSkillLockMs = 600f;

    /// <summary>压力档：带咏唱的 GCD 与三首歌的动画锁。</summary>
    public const float StressSongOrCastLockMs = 700f;

    /// <summary>压力档：短复唱 oGCD 的动画锁。</summary>
    public const float StressShortOgcdLockMs = 500f;

    // 三首歌：贤者之歌 / 军神之歌 / 放浪神之歌。它们是 oGCD，但语义上属于"咏唱/歌"族。
    private static readonly uint[] SongActionIds = [114, 116, 3559];

    // 短复唱 oGCD（≤30 秒）：失血箭 / 雨箭 / 碎心箭 / 九天连箭 / 绝峰箭 / 后跃射击 / 冲刺。
    // 压力档把它们压到 500ms，用来观察"锁更短时能不能多插一发"。
    private static readonly uint[] ShortOgcdActionIds = [110, 112, 117, 3558, 7404, 7557, 36975];

    /// <summary>
    /// 按档位取一份动作表。`Default` 返回同一个实例（不分配、不改值），其余档位返回重写锁值的新数组。
    /// </summary>
    public static IReadOnlyList<SimulatedActionSpec> Apply(
        IReadOnlyList<SimulatedActionSpec> actions, BardLockProfileKind profile)
    {
        ArgumentNullException.ThrowIfNull(actions);
        if (profile == BardLockProfileKind.Default)
            return actions;

        var result = new SimulatedActionSpec[actions.Count];
        for (var index = 0; index < actions.Count; index++)
        {
            var spec = actions[index];
            result[index] = spec with { AnimationLockMs = LockMsFor(spec, profile) };
        }

        return result;
    }

    /// <summary>单个动作在指定档位下的动画锁（毫秒）。默认档返回动作表里声明的值。</summary>
    public static float LockMsFor(in SimulatedActionSpec spec, BardLockProfileKind profile)
    {
        if (profile == BardLockProfileKind.Default)
            return spec.AnimationLockMs;

        // 药水不属于动作族划分：两档都保持 1500ms，避免把道具锁混进武器技能的压力档。
        if (spec.Kind == SimulatedActionKind.Potion)
            return spec.AnimationLockMs;

        if (spec.CastMs > 0 || Array.IndexOf(SongActionIds, spec.ActionId) >= 0)
            return StressSongOrCastLockMs;

        if (spec.Kind == SimulatedActionKind.Gcd)
            return StressWeaponSkillLockMs;

        if (Array.IndexOf(ShortOgcdActionIds, spec.ActionId) >= 0)
            return StressShortOgcdLockMs;

        return StressWeaponSkillLockMs;
    }
}
