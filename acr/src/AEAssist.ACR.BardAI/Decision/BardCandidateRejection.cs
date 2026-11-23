namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 一条目录动作**没进候选域**的原因。审计表要能区分五种完全不同的"零次"：
/// 没有事实（<see cref="NoCanonicalId"/> / <see cref="NoFacts"/> / <see cref="Superseded"/>）、
/// 机制上打不了（<see cref="Mechanics"/>）、被硬禁令挡住（<see cref="HardFilter"/>）、
/// 被启发式裁剪（<see cref="HeuristicPrune"/>）、以及读数退化（<see cref="NonFiniteGain"/>）。
/// 框架接管的动作保留历史目录序号，记为 <see cref="FrameworkManaged"/>。
///
/// <para>
/// 车道不在这张表里：车道是目录标签决定的静态事实，不属于"被拒"；某一发只会在它自己的车道里被枚举。
/// </para>
/// </summary>
public enum BardCandidateRejection : byte
{
    /// <summary>没有被拒。</summary>
    None = 0,

    /// <summary>目录项的规范 id 为 0（药水这类不在决策域里的动作）。</summary>
    NoCanonicalId = 1,

    /// <summary>事实表里没有这个动作（机制事实缺失）。</summary>
    NoFacts = 2,

    /// <summary>被更高等级形态替换（低级形态不进域）。</summary>
    Superseded = 3,

    /// <summary>内核机制判定不合法（复唱、射程、前提、织入槽、预拉、DoT 跳数）。</summary>
    Mechanics = 4,

    /// <summary>约束集硬禁令（玩家禁、时间轴门、复活 DoT 门）。</summary>
    HardFilter = 5,

    /// <summary>启发式裁剪（恢复期爆发锁、歌轴换歌）。</summary>
    HeuristicPrune = 6,

    /// <summary>收益读数非有限（估值退化，不该发生）。</summary>
    NonFiniteGain = 7,

    /// <summary>候选缓冲满（容量配置不足）。</summary>
    BufferFull = 8,

    /// <summary>由宿主负责施放的共通技能。</summary>
    FrameworkManaged = 9,

    /// <summary>枚举长度（不是合法取值）。</summary>
    Count = 10,
}
