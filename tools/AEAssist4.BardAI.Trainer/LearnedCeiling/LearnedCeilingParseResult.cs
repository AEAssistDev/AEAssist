namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 一份参考 parse 的天花板读数：参考整场威力（M 个种子均值）、中位 GCD、是否开第二 boss 路由，以及全部结构性状态。
/// </summary>
public sealed record LearnedCeilingParseResult(
    string Set,
    int Rank,
    double ReferencePower,
    long? GcdMs,
    bool SecondTarget,
    IReadOnlyList<LearnedCeilingStateResult> States);
