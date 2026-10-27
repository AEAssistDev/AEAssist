namespace AEAssist.ACR.Shared.Planning;

/// <summary>
/// 样本的**证据等级**（<c>docs/contracts/planner-v1.md</c> "样本与产物"）。等级是样本的属性，
/// 不是训练时的可选标注：<see cref="Oracle"/> 是"可证最优"，<see cref="Model"/> 只是"模型认为好"，
/// 两者混在一份训练集里而不标等级，等于让模型去拟合自己的猜测。
///
/// <para>
/// 数值即"可信度序"（小者更强）：<see cref="Oracle"/> &lt; <see cref="HighBudgetTeacher"/> &lt;
/// <see cref="Model"/> &lt; <see cref="Heuristic"/>。
/// </para>
/// </summary>
public enum PlanEvidenceLevel : byte
{
    /// <summary>精确搜索得到的（可证最优/可证不可行）。</summary>
    Oracle = 0,
    /// <summary>高预算老师搜索得到的（大概率好，但没有最优性证明）。</summary>
    HighBudgetTeacher = 1,
    /// <summary>模型给出的策略输出。</summary>
    Model = 2,
    /// <summary>启发式规则给出的。</summary>
    Heuristic = 3
}
