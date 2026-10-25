namespace AEAssist.ACR.BardAI.Ai;

/// <summary>
/// plan 仲裁的开关（P4）。**A8a-3b 起只剩兼容壳**：<see cref="BardPolicy.PlanMode"/> 只存值，
/// 不再建 <see cref="BardPlanLayer"/>，也不改变任何决策（意图层已删）。
/// <para>
/// 契约见 `src/AEAssist.ACR.BardAI/AGENTS.md`：plan 只加分、不打 mask、不新增参数；
/// 它曾靠"没有活跃 plan 时逐位等于旧 intent argmax"做到零回退。枚举与
/// <see cref="BardPlanLayer"/> 文件保留到训练器开关清理完。
/// </para>
/// </summary>
public enum BardPlanMode : byte
{
    /// <summary>默认：什么也不做（兼容壳下所有取值等价）。</summary>
    Off,

    /// <summary>历史上的零回退探针：仲裁支路开着但任何 plan 都不许进入。现在等价于 <see cref="Off"/>。</summary>
    Idle,

    /// <summary>历史上的仲裁模式：谓词机进入/退出，活跃 plan 给对应意图加一次加成。现在等价于 <see cref="Off"/>。</summary>
    Arbitrate,

    /// <summary>
    /// 历史上的隔离模式：只开窗末 DoT clip 这一台（<see cref="BardPlanPredicate.WindowDotClip"/>）。
    /// 现在等价于 <see cref="Off"/>。
    /// </summary>
    Clip,
}
