namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>
/// 战斗角色（职能），值对齐游戏 <c>ClassJob.Role</c> 列。角色由帧从游戏表采样，
/// 见 <see cref="PlayerSnapshot.Role"/> 与 <see cref="PartyMemberSnapshot.Role"/>。
///
/// **契约只给数据，不给"谁优先"**：把 DPS 拆成近战/远程/法系是游戏自己的分法，丢掉了就再也拿不回来
/// （远程队友优先、法系绑舞伴这类需求迟早要来）；"先照顾坦克还是先照顾治疗"是 ACR 的策略，写在 ACR 里。
///
/// 契约**不提供** <see cref="JobId"/> → 本枚举的手写映射表：那张表是内容知识，新职业加进来时会静默落进
/// 兜底分支（不报错，但挑错人）。
/// </summary>
public enum JobRole : byte
{
    /// <summary>未知（游戏对非战斗职业报 0）。</summary>
    None = 0,
    /// <summary>防护职业。</summary>
    Tank = 1,
    /// <summary>近战物理输出。</summary>
    MeleeDps = 2,
    /// <summary>远程物理输出。</summary>
    RangedDps = 3,
    /// <summary>治疗职业。</summary>
    Healer = 4,
    /// <summary>远程魔法输出。</summary>
    MagicDps = 5
}
