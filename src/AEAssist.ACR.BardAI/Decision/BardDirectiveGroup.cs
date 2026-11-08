using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 学习指挥层的决策组：一个组一条二值位，L2 只决定"这组现在打不打"。
///
/// <para>
/// 组是 L1 与 L2 之间的唯一接口。L1 只认动作，不认"什么时候该开爆发"；L2 只认组，不认
/// "组里哪一发更值"。所以组的边界必须是一条稳定的语义边界（同一资源/同一机制），
/// 否则"组内顺序交给 L1 的精确威力"这句话就不成立。
/// </para>
/// <para>
/// 顺序与位号绑定（<see cref="BardDirective"/> 按 <c>(int)group - 1</c> 取位），只能追加在末尾：
/// 中间插一个组会把所有已保存的位向量整体错位。唯一的例外是 §7 把"三首歌"从一组拆成三组：
/// 原来那一格的位号留给贤者（<see cref="SongBallad"/>），另外两首追加在末尾——它们都是 Fire 组，
/// 所以 <see cref="BardDirective.ReleaseMask"/> 必须按方向算，不能再假设"前四格是 Fire"。
/// </para>
/// </summary>
public enum BardDirectiveGroup : byte
{
    /// <summary>不在任何组里：L1 自己估值，L2 不管（DoT、填充、AoE、防御）。</summary>
    None = 0,

    /// <summary>队伍增伤的开关：猛者强击、战斗之声。</summary>
    Party = 1,

    /// <summary>光明神的最终乐章（按尾声数取档，零直接威力）。</summary>
    Finale = 2,

    /// <summary>贤者的叙事谣（零直接威力，诗心给碎心箭组减复唱）。</summary>
    SongBallad = 3,

    /// <summary>纷乱箭与爆发药（零直接威力，只改下一发的段数）。</summary>
    BarragePotion = 4,

    /// <summary>绝峰箭与爆破箭（灵魂之声的两段出口）。</summary>
    Apex = 5,

    /// <summary>完美音调（诗心的出口，按层数取档）。</summary>
    PitchPerfect = 6,

    /// <summary>死亡箭雨与碎心箭（共用三层充能）。</summary>
    Bloodletter = 7,

    /// <summary>
    /// 第 8 位：**已退休**（原"共鸣箭"）。共鸣箭只有`纷乱箭`给的 30 秒 proc，合法即打恒优于任何填充，
    /// 没有可学的时机问题；让它走 L2 的结果是"位不亮就整场 0 发"（150 秒实测 0 次，参考 1.5 次/分钟）。
    /// 位号留着不改：位向量是跨版本契约，抽掉中间一位会把后面所有位整体错位。
    /// </summary>
    Resonant = 8,

    /// <summary>九天连箭（15 秒固定复唱的高威力能力技）。</summary>
    Empyreal = 9,

    /// <summary>伶牙俐齿（一次续两条 DoT）。</summary>
    DotRefresh = 10,

    /// <summary>军神的赞美歌（零直接威力，诗心给军神加速）。</summary>
    SongArmy = 11,

    /// <summary>放浪神的小步舞曲（零直接威力，诗心给完美音调层数）。</summary>
    SongMinuet = 12,
}

/// <summary>
/// 位的方向：同一个位在两种组里含义相反，必须由组表说清楚，不能靠调用方记得。
/// </summary>
public enum BardDirectiveMode : byte
{
    /// <summary>1 = 现在必须打（组内动作零直接威力，L1 不估值）。</summary>
    Fire = 0,

    /// <summary>1 = 允许打，0 = 不许打；组内动作仍由 L1 按精确收益排序。</summary>
    Release = 1,
}

