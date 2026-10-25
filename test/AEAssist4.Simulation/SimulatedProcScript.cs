using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace AEAssist4.Simulation;

/// <summary>
/// 一场推演里**每一处运气**的显式脚本。世界不再自己"掷"——脚本是一等输入，缺省时才回落到内置节拍。
///
/// 两个接缝各自独立地由本类型接管（空集合 / 空列表 = **这个接缝不声明**，继续走世界原有的确定性节拍）：
///   * 鹰眼：<see cref="HawksEyeAfterWeaponUse"/> 是"第几次武器技能提交之后给一次鹰眼"的集合（1-based，
///     数的是**全局武器技能提交序号**，见 `SimulatedCombatWorld` 的 `_weaponUseCount`）；
///   * 诗心：<see cref="RepertoirePerSong"/> 按"第几首歌（1-based，按**唱**歌计）"给一份逐跳脚本，
///     每个 bool 表示那一跳 DoT 判定是否给 1 层（或贤者歌的"获得诗心"事件，灵魂之声照样 +5）。
///
/// **兼容性保证**：脚本缺失（null）或者两个集合都为空时，世界的读数与引入本类型之前**逐位相同**。
/// 这条不是约定而是被回归测试钉死的（`ProcScriptTests.AbsentScriptKeepsThePreScriptBaseline`）。
///
/// 类型不可变：构造时拷贝输入并包成只读视图，声明之后没有任何写入口。
/// </summary>
public sealed class SimulatedProcScript
{
    /// <summary>
    /// 空脚本：两个接缝都不声明。它与"没有声明脚本"逐位相同——留着它是因为调用方常常要
    /// "先有一份可传的值"，而不是为了表达"一个 proc 也不给"。
    /// </summary>
    public static SimulatedProcScript Empty { get; } = new();

    /// <summary>
    /// 鹰眼：这些**武器技能提交序号**（1-based）之后立刻给一次鹰眼。
    /// 空集合 = 这个接缝不声明，世界继续按 `EveryNthUse` 的内置节拍给。
    /// </summary>
    public IReadOnlySet<int> HawksEyeAfterWeaponUse { get; }

    /// <summary>
    /// 诗心：按第 N 首歌（1-based，从 1 起；一首歌唱两次算两首）给一份逐跳脚本。
    /// 内层第 M 个 bool = 这首歌开始以来的第 M 跳 DoT 判定是否给 1 层；越界 = 这一跳不给。
    /// 空列表（或某首歌的列表为空）= 这个接缝不声明 / 这首歌不给。
    /// 下标活在量谱模型里：死亡把量谱打回初值时模型换一份新的，歌序号从新模型的第 1 首重新起数
    ///（整场累计的"第几首歌"不在本类型里）。
    /// </summary>
    public IReadOnlyList<IReadOnlyList<bool>> RepertoirePerSong { get; }

    /// <summary>脚本里声明的发放次数之和（鹰眼序号数 + 诗心 true 的个数）。给报告用，不含任何推演中的实际发放。</summary>
    public int ScriptedGrantCount { get; }

    /// <summary>
    /// 按集合/数组构造。两个参数都可为 null（= 那个接缝不声明）。
    /// 鹰眼序号必须 ≥ 1；重复序号会去重（集合语义），但显式传 0 或负数当场抛——
    /// 那是"1-based 契约"被用错了，静默吞掉只会让脚本看起来生效而实际差一位。
    /// </summary>
    public SimulatedProcScript(
        IEnumerable<int>? hawksEyeAfterWeaponUse = null,
        IEnumerable<IEnumerable<bool>>? repertoirePerSong = null)
    {
        var hawksEye = new HashSet<int>();
        if (hawksEyeAfterWeaponUse is not null)
        {
            foreach (var ordinal in hawksEyeAfterWeaponUse)
            {
                ArgumentOutOfRangeException.ThrowIfLessThan(ordinal, 1, nameof(hawksEyeAfterWeaponUse));
                hawksEye.Add(ordinal);
            }
        }

        HawksEyeAfterWeaponUse = hawksEye.ToFrozenSet();

        var songs = new List<IReadOnlyList<bool>>();
        var grants = 0;
        if (repertoirePerSong is not null)
        {
            foreach (var song in repertoirePerSong)
            {
                ArgumentNullException.ThrowIfNull(song, nameof(repertoirePerSong));
                var ticks = new List<bool>(song);
                foreach (var grant in ticks)
                {
                    if (grant)
                        grants++;
                }

                songs.Add(new ReadOnlyCollection<bool>(ticks));
            }
        }

        RepertoirePerSong = new ReadOnlyCollection<IReadOnlyList<bool>>(songs);
        ScriptedGrantCount = HawksEyeAfterWeaponUse.Count + grants;
    }
}
