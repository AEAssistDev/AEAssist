namespace AEAssist4.BardAI.Trainer.Pi0;

/// <summary>
/// π₀ 行为克隆的全部固定常量（种子、槽距、训练超参、产物路径）。集中在一处，报告与测试读同一份。
/// </summary>
public static class Pi0Constants
{
    /// <summary>重放与闭环共用的运气种子（CRN）：同一 parse 在数据集、参考、π₀ 闭环里看到同一份运气脚本。</summary>
    public const ulong ProcSeed = 0x5EED_0001UL;

    /// <summary>闭环与数据集的推进步长（毫秒）。</summary>
    public const int StepMs = 10;

    /// <summary>织入槽间距（毫秒）：每个 GCD 之后按 700 ms 网格取 oGCD 决策点。</summary>
    public const int SlotMs = 700;

    /// <summary>每个 GCD 窗口内的织入槽数（t_g + 0, 700, 1400；第 4 个槽落在下一 GCD 之后，不取）。</summary>
    public const int SlotsPerGcd = 3;

    /// <summary>主标签的前瞻槽数 N=1（只取槽自身窗口内的第一个 oGCD 施放）。</summary>
    public const int DefaultLabelN = 1;

    /// <summary>敏感性标签的前瞻槽数 N=3。</summary>
    public const int SensitivityLabelN = 3;

    /// <summary>训练轮数（固定）。</summary>
    public const int Epochs = 12;

    /// <summary>Adam 学习率。</summary>
    public const double LearningRate = 0.01;

    /// <summary>mini-batch 大小。</summary>
    public const int BatchSize = 64;

    /// <summary>权重 L2 系数（仅作用于 W，不作用于 bias）。</summary>
    public const double L2 = 1e-4;

    /// <summary>训练打乱用的固定种子。</summary>
    public const ulong TrainSeed = 0x0BAD_C0DE_0001UL;

    /// <summary>按 parse 留出的随机划分种子。</summary>
    public const ulong SplitSeed = 0x5EED_5EED_0002UL;

    /// <summary>闭环区间的 bootstrap 种子。</summary>
    public const ulong BootstrapSeed = 0x0B00_7511_0003UL;

    /// <summary>bootstrap 重采样次数。</summary>
    public const int BootstrapResamples = 2000;

    /// <summary>按 parse 留出：训练比例（80%）。</summary>
    public const int ParseTrainPercent = 80;

    /// <summary>报告输出路径（相对仓库根，artifacts 已 gitignore）。</summary>
    public const string ReportPath = "artifacts/reports/pi0/pi0-report.json";

    /// <summary>boss 留出的训练集（reference + reference-101，40 条）。</summary>
    public static readonly string[] BossTrainSets = ["reference", "reference-101"];

    /// <summary>boss 留出的验证集（reference-102，20 条）；闭环也只在它上跑。</summary>
    public const string BossHeldOutSet = "reference-102";

    /// <summary>全部参考集（顺序 = 报告顺序）。</summary>
    public static readonly string[] AllSets = ["reference", "reference-101", "reference-102"];
}
