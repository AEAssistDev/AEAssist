namespace AEAssist4.BardAI.Trainer.Policy;

/// <summary>策略参数文档（落盘 JSON）：schema、词表键（顺序即类下标）、候选数、特征数、种子、W（行主序 [类, 特征]）与 bias。足以在不重训的前提下重建模型。</summary>
/// <param name="Schema">文档 schema。</param>
/// <param name="Name">模型名（基线或一轮）。</param>
/// <param name="CandidateCount">类数。</param>
/// <param name="Features">特征维数。</param>
/// <param name="Seed">训练初始化种子（十六进制字符串）。</param>
/// <param name="VocabularyKeys">词表键，下标 = 类下标。</param>
/// <param name="Weights">W 行主序。</param>
/// <param name="Bias">bias。</param>
public sealed record LearnedDaggerModelDocument(
    string Schema,
    string Name,
    int CandidateCount,
    int Features,
    string Seed,
    IReadOnlyList<string> VocabularyKeys,
    double[] Weights,
    double[] Bias);
