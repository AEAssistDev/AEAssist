using System.Collections.Frozen;
using System.Collections.ObjectModel;

namespace AEAssist4.JobPack;

// 职业中立，数据由职业包声明。

/// <summary>
/// 鹰眼这条接缝的证据等级：它回答"这份脚本是怎么来的"，决定世界该信谁。
///
/// 为什么必须有这一档：按全局武器技能序号声明的脚本与按逐发因果观测声明的脚本，在同一次提交里
/// 给出相反答案的失败症状完全不同（一个多发、一个少发），把两者 OR 起来就变成"哪个更容易给就给"，
/// 那不是复现日志，那是把日志读漏的部分用另一半补上。等级必须显式，不能在 `ProcAllows` 里猜。
/// </summary>
public enum SimulatedProcEvidence : byte
{
    /// <summary>没有脚本：世界按 `ProcPermille` 概率采样（引入脚本之前的行为，逐位保留）。</summary>
    Unscripted = 0,

    /// <summary>
    /// 只有 cast：从"打过辉煌箭/影噬箭"倒推出的序号假设，配合回看窗口补齐可挂点。
    /// 这是推断，不是观测——它比"没有"强，但不能当证据等级用。
    /// </summary>
    CastOnlyInference = 1,

    /// <summary>
    /// 读到了 v2 日志里每次 grant 的因果证据（packet / extraAbility 双路 join）。
    /// 这一档只发有证据的那几发：不 OR 回看窗口、不补最近前驱、不回落到概率采样；
    /// 集合为空就表示"日志证明一次都没有"，而不是"没有脚本，请随机"。
    /// </summary>
    GrantObserved = 2,
}

/// <summary>
/// 一场推演里每一处运气的显式脚本。世界不自己掷：脚本是一等输入，缺省时才回落到内置节拍。
///
/// 两个接缝各自独立地由本类型接管（空集合 / 空列表 = 这个接缝不声明，继续走世界原有的确定性节拍）：
///   * 鹰眼：<see cref="HawksEyeAfterWeaponUse"/> 是"第几次武器技能提交之后给一次鹰眼"的集合（1-based，
///     数的是全局武器技能提交序号，见 `SimulatedCombatWorld` 的 `_weaponUseCount`）；
///   * 诗心：<see cref="RepertoirePerSong"/> 按"第几首歌（1-based，按唱歌计）"给一份逐次判定脚本，
///     每个 bool 表示这次歌判定是否给 1 层（或贤者歌的"获得诗心"事件，灵魂之声照样 +5）。
///
/// 兼容性保证：脚本缺失（null）或者两个集合都为空时，世界的读数与没有脚本时逐位相同。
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
    /// 鹰眼：这些武器技能提交序号（1-based）之后立刻给一次鹰眼。
    /// 空集合 = 这个接缝不声明，世界继续按 `SimulatedAppliedStatus.ProcPermille` 的概率采样给。
    /// </summary>
    public IReadOnlySet<int> HawksEyeAfterWeaponUse { get; }

    /// <summary>
    /// 鹰眼的逐发通道：`(动作 id, 这个动作自己的第几次成功提交)` → 这一发到底给不给。
    ///
    /// 为什么要有第二条通道：<see cref="HawksEyeAfterWeaponUse"/> 是按全局武器技能序号声明的，
    /// 而"第 k 发武器技能"在世界里是成功提交才推进的。记录侧只能数"记录下来的第几发 GCD"，
    /// 重放漏掉一发此后每个序号就整体前移一位；回看 12 格只能吸收一格以内的错位。
    /// 按全局序号的匹配全部卡在这上面。
    ///
    /// 逐发通道换了一个不受漏发影响的键：`(动作 id, useOrdinal)` 数的是"这个动作自己成功提交了
    /// 几次"，漏掉一发别的动作不会让它错位，漏掉同一动作的一发只会少一位（而那一发的判定本来就
    /// 没有对应的日志证据）。日志里 `1003861`（鹰眼）的每个 `applybuff` 都能唯一归因到紧跟其前的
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
    /// 鹰眼这条接缝的证据等级。语音见 <see cref="SimulatedProcEvidence"/>：
    /// `GrantObserved` 表示这份脚本来自日志里每次 grant 的因果证据，世界只发有证据的那几发，
    /// 不与序号回看通道取并集、不回落到概率采样（空集合 = 日志证明零次发放）。
    ///
    /// 未显式给等级、但声明了任一通道时，等级解析成 <see cref="SimulatedProcEvidence.CastOnlyInference"/>——
    /// 那正是老调用的语义（按记录倒推的序号假设），逐位不变。
    /// </summary>
    public SimulatedProcEvidence HawksEyeEvidence { get; }

    private readonly IReadOnlyDictionary<SimulatedProcKind, SimulatedStatusProcChannel> _statusProcs;

    /// <summary>
    /// 按集合/数组构造。两个参数都可为 null（= 那个接缝不声明）。
    /// 鹰眼序号必须 ≥ 1；重复序号会去重（集合语义），但显式传 0 或负数当场抛——
    /// 那是"1-based 契约"被用错了，静默吞掉只会让脚本看起来生效而实际差一位。
    /// </summary>
    public SimulatedProcScript(
        IEnumerable<int>? hawksEyeAfterWeaponUse = null,
        IEnumerable<IEnumerable<bool>>? repertoirePerSong = null,
        IReadOnlyDictionary<uint, IReadOnlySet<int>>? hawksEyeAfterActionUse = null,
        SimulatedProcEvidence hawksEyeEvidence = SimulatedProcEvidence.Unscripted,
        IReadOnlyDictionary<SimulatedProcKind, SimulatedStatusProcChannel>? statusProcs = null)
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

        // 证据等级：显式给了就用它；没给但声明了任一鹰眼通道 ⇒ 老调用的语义（按记录倒推的假设）。
        // 显式 `GrantObserved` 却两个通道都空是合法的：那表示"日志证明零次发放"，世界必须一发都不给。
        HawksEyeEvidence = hawksEyeEvidence != SimulatedProcEvidence.Unscripted
            ? hawksEyeEvidence
            : HawksEyeAfterWeaponUse.Count > 0 || perActionGrants > 0
                ? SimulatedProcEvidence.CastOnlyInference
                : SimulatedProcEvidence.Unscripted;

        var channels = new Dictionary<SimulatedProcKind, SimulatedStatusProcChannel>();
        if (statusProcs is not null)
        {
            foreach (var (kind, channel) in statusProcs)
            {
                if (kind == SimulatedProcKind.None)
                    continue;
                ArgumentNullException.ThrowIfNull(channel, nameof(statusProcs));
                channels[kind] = channel;
            }
        }

        if (!channels.ContainsKey(SimulatedProcKind.HawksEye)
            && (HawksEyeEvidence != SimulatedProcEvidence.Unscripted
                || HawksEyeAfterActionUse.Count > 0
                || HawksEyeAfterWeaponUse.Count > 0))
        {
            channels[SimulatedProcKind.HawksEye] = new SimulatedStatusProcChannel(
                HawksEyeAfterWeaponUse,
                HawksEyeAfterActionUse,
                HawksEyeEvidence);
        }

        _statusProcs = new ReadOnlyDictionary<SimulatedProcKind, SimulatedStatusProcChannel>(channels);
    }

    /// <summary>
    /// 按通用 proc 种类查询脚本裁决：命中已声明的脚本通道时返回 <c>true</c>/<c>false</c>；
    /// 未声明该通道（且不是 <see cref="SimulatedProcEvidence.GrantObserved"/>）时返回 <c>null</c>，由调用方回落到概率采样。
    /// </summary>
    public bool? TryEvaluateStatusProc(SimulatedProcKind kind, uint actionId, int useOrdinal, int weaponUseOrdinal)
    {
        if (kind == SimulatedProcKind.None || !_statusProcs.TryGetValue(kind, out var channel))
            return null;

        if (channel.Evidence == SimulatedProcEvidence.GrantObserved)
        {
            return channel.AfterActionUse.Count > 0
                && channel.AfterActionUse.TryGetValue(actionId, out var observed)
                && observed.Contains(useOrdinal);
        }

        if (channel.AfterActionUse.Count > 0
            && channel.AfterActionUse.TryGetValue(actionId, out var ordinals)
            && ordinals.Contains(useOrdinal))
        {
            return true;
        }

        if (channel.AfterWeaponUse.Count > 0
            && weaponUseOrdinal > 0
            && channel.AfterWeaponUse.Contains(weaponUseOrdinal))
        {
            return true;
        }

        if (channel.AfterActionUse.Count > 0 || channel.AfterWeaponUse.Count > 0)
            return false;

        return null;
    }
}
