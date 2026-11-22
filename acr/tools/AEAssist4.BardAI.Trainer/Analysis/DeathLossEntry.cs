namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条归因条目（top 表的行）。它比较的是**两个分支的组均值损失**，不是 rollout 的悔值：
/// `ChosenLoss` 是这一格所在分支的均值，`AlternativeLoss` 是同相位里另一分支的均值，
/// `Delta = ChosenLoss − AlternativeLoss`（正 = 选中的分支更吃亏）。
///
/// <para>
/// `Verdict` 在 `|Delta| ≤ 门槛` 时固定写 `within-noise`，不给建议；否则写
/// `switch-to-&lt;alt&gt;` 或 `keep-&lt;chosen&gt;`。建议只映射到既有 gate 的位置
/// （<paramref name="GateTarget"/>），不带任何参数值——本阶段不改默认值。
/// </para>
/// </summary>
/// <param name="Category">决策类别。</param>
/// <param name="CellName">证据格子名。</param>
/// <param name="KeyPoint">关键点标签。</param>
/// <param name="AtMs">决策时刻（复活边）。</param>
/// <param name="Chosen">这一格实际走的分支。</param>
/// <param name="Alternative">同相位里更划算（或更差）的另一分支。</param>
/// <param name="ChosenLoss">所选分支的组均值损失。</param>
/// <param name="AlternativeLoss">另一分支的组均值损失。</param>
/// <param name="CellLoss">这一格自己的损失。</param>
/// <param name="Delta">`ChosenLoss − AlternativeLoss`。</param>
/// <param name="Verdict">`within-noise` / `switch-to-&lt;alt&gt;` / `keep-&lt;chosen&gt;`。</param>
/// <param name="GateTarget">建议落点（既有 gate 的源码位置），不改默认值。</param>
internal sealed record DeathLossEntry(
    string Category,
    string CellName,
    string KeyPoint,
    long AtMs,
    string Chosen,
    string Alternative,
    double ChosenLoss,
    double AlternativeLoss,
    double CellLoss,
    double Delta,
    string Verdict,
    string GateTarget);
