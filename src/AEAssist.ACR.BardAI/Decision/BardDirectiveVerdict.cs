using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;

namespace AEAssist.ACR.BardAI.Decision;

/// <summary>
/// 指挥层对一个动作的三档裁定：跳过 / 放行 / 必须打。
/// </summary>
public enum BardDirectiveVerdict : byte
{
    /// <summary>这一位关着：不进 L1 候选域（不是"非法"，是"现在不该由 L1 挑"）。</summary>
    Skip = 0,

    /// <summary>L1 自己按精确收益排序。</summary>
    Allow = 1,

    /// <summary>组被点着：有合法候选就先打（L1 不估值）。</summary>
    Fire = 2,
}

