namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一条模式在一次运行里的归宿：过门成为候选，还是没成以及第一原因。每个终态的条数加起来必须等于模式总数。
/// </summary>
internal enum GenePatternStatus : byte
{
    /// <summary>贪心与重解选了同一个动作（regret 恒 0），没有可挖的差异。</summary>
    NoDifference = 0,

    /// <summary>一条可评条目都没有：支持度为 0，谈不上平均悔值。</summary>
    Unscored = 1,

    /// <summary>平均悔值没有严格大于门槛（默认 0 只放正的进来）。</summary>
    Mean = 2,

    /// <summary>可评条数不到支持度门。</summary>
    Support = 3,

    /// <summary>过了门槛，但要表达它今天没有对应机制。</summary>
    NotExecutable = 4,

    /// <summary>过门且已翻成候选。</summary>
    Passing = 5
}
