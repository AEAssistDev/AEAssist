using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 组表：动作 → 组、组 → 方向与成员。**这是 L2 决策空间的唯一定义处**。
///
/// <para>
/// 成员按规范动作 id 写死（100 级形态）。不按标签（<see cref="BardActionTag"/>）自动分组：
/// 标签是给特征/权重用的粗分类，组是给学习层用的决策边界，两者混用会让"加一个同标签动作"
/// 悄悄改变 L2 的位向量长度。
/// </para>
/// <para>
/// 爆发药不在表里：它不在包的动作目录中（<see cref="BardActions.PotionEntry"/> 只给方案解析），
/// 闭环里没有提交路径。T1 的读数因此是"BarragePotion 组只含纷乱箭"，偏差写在报告里。
/// </para>
/// <para>
/// **三首歌各自一位**（§7 Step 2）：原来合成一个 Song 位时，L2 回答的是"现在唱歌吗"，
/// 而"唱哪首"由 `BardSongCutGate` 的周期顺序替它回答。拆开之后这个问题回到学习层，
/// 代价是位宽从 10 变 12（见 <see cref="BardDirective.BitCount"/>）。
/// </para>
/// <para>
/// **第 8 位（原共鸣箭）已退休、没有成员**：proc 类动作（共鸣箭、尾声）合法即打恒优于任何填充，
/// 没有可学的时机问题，交给 L1 的精确收益排序；让它们走 L2 只会得到"位不亮就整场不打"。
/// 位号不抽掉，是因为位向量与入包策略文件都按位号解释。
/// </para>
/// </summary>
public static class BardDirectiveGroups
{
    /// <summary>一组的组成员（规范 id，升序）。空组返回空 span（目前只有退休的第 8 位）。</summary>
    public static ReadOnlySpan<int> MembersOf(BardDirectiveGroup group) => group switch
    {
        // 猛者强击 / 战斗之声：队伍增伤，零直接威力。
        BardDirectiveGroup.Party => [101, 118],
        // 光明神的最终乐章：按尾声数取档。
        BardDirectiveGroup.Finale => [25785],
        // 贤者的叙事谣 / 军神的赞美歌 / 放浪神的小步舞曲：各占一位（§7 Step 2）。
        BardDirectiveGroup.SongBallad => [114],
        BardDirectiveGroup.SongArmy => [116],
        BardDirectiveGroup.SongMinuet => [3559],
        // 纷乱箭：让下一发单体武器技能变多段。
        BardDirectiveGroup.BarragePotion => [107],
        // 绝峰箭 / 爆破箭。
        BardDirectiveGroup.Apex => [16496, 25784],
        // 完美音调：诗心出口。
        BardDirectiveGroup.PitchPerfect => [7404],
        // 死亡箭雨 / 碎心箭：共用三层充能。
        BardDirectiveGroup.Bloodletter => [117, 36975],
        // 退休位：共鸣箭（36976）不再受 L2 管，见类型注释。
        BardDirectiveGroup.Resonant => [],
        BardDirectiveGroup.Empyreal => [3558],
        BardDirectiveGroup.DotRefresh => [3560],
        _ => [],
    };

    /// <summary>这一组的位方向。<see cref="BardDirectiveGroup.None"/> 没有方向，必须抛。</summary>
    public static BardDirectiveMode ModeOf(BardDirectiveGroup group) => group switch
    {
        BardDirectiveGroup.Party
            or BardDirectiveGroup.Finale
            or BardDirectiveGroup.SongBallad
            or BardDirectiveGroup.SongArmy
            or BardDirectiveGroup.SongMinuet
            or BardDirectiveGroup.BarragePotion => BardDirectiveMode.Fire,
        BardDirectiveGroup.Apex
            or BardDirectiveGroup.PitchPerfect
            or BardDirectiveGroup.Bloodletter
            or BardDirectiveGroup.Resonant
            or BardDirectiveGroup.Empyreal
            or BardDirectiveGroup.DotRefresh => BardDirectiveMode.Release,
        _ => throw new ArgumentOutOfRangeException(nameof(group), group, "None carries no directive bit."),
    };

    /// <summary>这一组是不是某一首歌（三个 Fire 位共享"到点即唱"与平手标签的语义）。</summary>
    public static bool IsSong(BardDirectiveGroup group) => group
        is BardDirectiveGroup.SongBallad
        or BardDirectiveGroup.SongArmy
        or BardDirectiveGroup.SongMinuet;

    /// <summary>动作属于哪一组；不在任何组里返回 <see cref="BardDirectiveGroup.None"/>。</summary>
    public static BardDirectiveGroup GroupOf(int actionId) => actionId switch
    {
        101 or 118 => BardDirectiveGroup.Party,
        25785 => BardDirectiveGroup.Finale,
        114 => BardDirectiveGroup.SongBallad,
        116 => BardDirectiveGroup.SongArmy,
        3559 => BardDirectiveGroup.SongMinuet,
        107 => BardDirectiveGroup.BarragePotion,
        16496 or 25784 => BardDirectiveGroup.Apex,
        7404 => BardDirectiveGroup.PitchPerfect,
        117 or 36975 => BardDirectiveGroup.Bloodletter,
        3558 => BardDirectiveGroup.Empyreal,
        3560 => BardDirectiveGroup.DotRefresh,
        _ => BardDirectiveGroup.None,
    };
}
