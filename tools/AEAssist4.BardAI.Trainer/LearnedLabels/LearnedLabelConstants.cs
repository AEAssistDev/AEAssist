namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// P2 标签数据集的常量：基础 CRN 种子、默认每集状态数与种子数、资源 1× 估值的归一化分母。
/// 分母与 <see cref="Learned.LearnedFeatureVector"/> 的 SV 100 / Repertoire 5 同口径。
/// </summary>
public static class LearnedLabelConstants
{
    /// <summary>P2 标签的基础种子（与 P0.5 的种子家族分开，避免两份数据共用同一世界）。</summary>
    public const ulong BaseSeed = 0x5EED_1ABE_2026_1106UL;

    /// <summary>每份 parse 默认状态上限（结构性 + 随机，见 <see cref="LearnedLabelCutSampler"/>）。</summary>
    public const int DefaultStatesPerParse = 300;

    /// <summary>每个候选的 CRN 种子数 M 默认值（计划 §5 第 4 步 M≈4–8）。</summary>
    public const int DefaultSeeds = 8;

    /// <summary>灵魂之声满量（归一化分母）。</summary>
    public const double SoulVoiceCap = 100d;

    /// <summary>诗心满层（归一化分母）。</summary>
    public const double RepertoireCap = 5d;

    /// <summary>
    /// 1× 估值的单位：同步点之前续跑的平均每 GCD 伤害（一个资源单位 = 一个 GCD 的平均价值）。
    /// 这是本步的取值选择（计划只给出"0 与 1×"两档，未规定换算），在报告里写明。
    /// </summary>
    public const string LeftoverUnitRule = "1x: leftover = (SV/100 + Repertoire/5) * mean damage per GCD of the continuation";
}
