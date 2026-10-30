using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace AEAssist4.Simulation;

/// <summary>
/// 一场推演里**每一处运气**的显式脚本。世界不再自己"掷"——脚本是一等输入，缺省时才回落到内置节拍。
///
/// 两个接缝各自独立地由本类型接管（空集合 / 空列表 = **这个接缝不声明**，继续走世界原有的确定性节拍）：
///   * 鹰眼：<see cref="HawksEyeAfterWeaponUse"/> 是"第几次武器技能提交之后给一次鹰眼"的集合（1-based，
///     数的是**全局武器技能提交序号**，见 `SimulatedCombatWorld` 的 `_weaponUseCount`）；
///   * 诗心：<see cref="RepertoirePerSong"/> 按"第几首歌（1-based，按**唱**歌计）"给一份逐次判定脚本，
///     每个 bool 表示这次歌判定是否给 1 层（或贤者歌的"获得诗心"事件，灵魂之声照样 +5）。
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
    /// 空集合 = 这个接缝不声明，世界继续按 `SimulatedAppliedStatus.ProcPermille` 的概率采样给。
    /// </summary>
    public IReadOnlySet<int> HawksEyeAfterWeaponUse { get; }

    /// <summary>
    /// 鹰眼的**逐发**通道：`(动作 id, 这个动作自己的第几次成功提交)` → 这一发到底给不给。
    ///
    /// 为什么要有第二条通道：<see cref="HawksEyeAfterWeaponUse"/> 是按**全局武器技能序号**声明的，
    /// 而"第 k 发武器技能"在世界里是**成功提交**才推进的。记录侧只能数"记录下来的第几发 GCD"，
    /// 重放漏掉一发此后每个序号就整体前移一位；回看 12 格只能吸收一格以内的错位。七次尝试
    /// （`docs/ai-acr/negative-results.md` §19 / §19.1 / §19.4 / §19.6）全部卡在这上面。
    ///
    /// 逐发通道换了一个**不受漏发影响**的键：`(动作 id, useOrdinal)` 数的是"这个动作自己成功提交了
    /// 几次"，漏掉一发**别的**动作不会让它错位，漏掉同一动作的一发只会少一位（而那一发的判定本来就
    /// 没有对应的日志证据）。日志里 `1003861`（鹰眼）的每个 `applybuff` 都能**唯一**归因到紧跟其前的
    /// 那一发 GCD（实测 946/946 段 gap ≤ 2 ms），所以这份映射是从数据读出来的，不是推的。
    ///
    /// 空字典 = 不声明这条通道，继续按 <see cref="HawksEyeAfterWeaponUse"/> 或概率采样判。
    /// </summary>
    public IReadOnlyDictionary<uint, IReadOnlySet<int>> HawksEyeAfterActionUse { get; }

    /// <summary>
    /// 诗心：按第 N 首歌（1-based，从 1 起；一首歌唱两次算两首）给一份逐次判定脚本。
    /// 内层第 M 个 bool = 这首歌开始以来的第 M 次诗心判定是否给 1 层；越界 = 这一次不给。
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
        IEnumerable<IEnumerable<bool>>? repertoirePerSong = null,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyeAfterActionUse = null)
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

        // 逐发通道：动作 id → 该动作自己第几次提交给一次鹰眼。序号契约与上面那条一致（1-based），
        // 0 或负数当场抛——那是"1-based 被用错"，静默吞掉只会让脚本看起来生效而实际差一位。
        var perAction = new Dictionary<uint, IReadOnlySet<int>>();
        var perActionGrants = 0;
        if (hawksEyeAfterActionUse is not null)
        {
            foreach (var (actionId, ordinals) in hawksEyeAfterActionUse)
            {
                ArgumentNullException.ThrowIfNull(ordinals, nameof(hawksEyeAfterActionUse));
                var set = new HashSet<int>();
                foreach (var ordinal in ordinals)
                {
                    ArgumentOutOfRangeException.ThrowIfLessThan(ordinal, 1, nameof(hawksEyeAfterActionUse));
                    set.Add(ordinal);
                }

                if (set.Count == 0)
                    continue;
                perActionGrants += set.Count;
                perAction[actionId] = set.ToFrozenSet();
            }
        }

        HawksEyeAfterActionUse = new ReadOnlyDictionary<uint, IReadOnlySet<int>>(perAction);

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
        ScriptedGrantCount = HawksEyeAfterWeaponUse.Count + perActionGrants + grants;
    }
}
