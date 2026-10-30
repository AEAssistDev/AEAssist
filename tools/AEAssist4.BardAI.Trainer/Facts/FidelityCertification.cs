namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// R1.4 的**认证门**（与 B6 的回归棘轮是两件事）。
///
/// 棘轮回答"这一版比上一版退步了吗"：阈值 = 实测 − 2.0 pp，只要不比上次差就算过。
/// 认证回答"世界到底复现了日志没有"：判据写死在本类的四个 <c>Target</c> 常量里
/// （<see cref="CastTarget"/> 99 % / <see cref="DotTarget"/> 95 % / <see cref="BuffTarget"/> 95 % /
/// <see cref="CriticalTarget"/> 100 %），达不到就是没达到，**不许用棘轮读数冒充**。
///
/// 四态（见 `docs/plans/2026-10-30-bard-top20-refactor-review.md` §4.4 "未测不得通过"）：
/// <list type="bullet">
/// <item><c>PASS</c>：分母非空且达到判据。</item>
/// <item><c>FAIL</c>：分母非空且未达到判据。</item>
/// <item><c>UNTESTED</c>：这一维度**这一轮根本量不出来**（分母为 0 或该维度尚未接线）。
/// 它不是"通过"，也不是"没通过"；任何 <c>UNTESTED</c> 都让整场认证不成立。</item>
/// <item><c>NOT-APPLICABLE</c>：这个副本里该维度**结构上不存在**（比如单目标副本没有"非主目标 DoT"），
/// 必须写明理由，不能拿它给没做的事开后门。</item>
/// </list>
public static class FidelityCertification
{
    /// <summary>认证报告的状态值（写进 JSON 的字符串就是这四个，不加第五个）。</summary>
    public static class Status
    {
        public const string Pass = "PASS";
        public const string Fail = "FAIL";
        public const string Untested = "UNTESTED";
        public const string NotApplicable = "NOT-APPLICABLE";
    }

    /// <summary>四个认证判据（计划 §9 的 R1.4 行：三副本 99/95/95/100）。</summary>
    public const double CastTarget = 0.99;
    public const double DotTarget = 0.95;
    public const double BuffTarget = 0.95;
    public const double CriticalTarget = 1.00;

    /// <summary>认证维度的一项：判据、实测、分母、状态与理由。</summary>
    /// <param name="Key">稳定键（写进 JSON，机读）。</param>
    /// <param name="Target">判据（0–1）。<c>UNTESTED</c> 时仍写出来，读者要知道差在哪。</param>
    /// <param name="Measured">实测值；分母为 0 时是 <c>null</c>（**不是 0**——0 会被读成"全错"）。</param>
    /// <param name="Numerator">命中数。</param>
    /// <param name="Denominator">分母；0 表示这一维度量不出来。</param>
    /// <param name="Status">四态之一。</param>
    /// <param name="Detail">人读的理由，必须能回答"为什么是这个状态"。</param>
    public readonly record struct Item(
        string Key,
        double Target,
        double? Measured,
        int Numerator,
        int Denominator,
        string Status,
        string Detail)
    {
        /// <summary>只有 <c>PASS</c> 算达成；<c>NOT-APPLICABLE</c> 不算不通过，但也不算达成。</summary>
        public bool Passed => Status == FidelityCertification.Status.Pass;
    }

    /// <summary>
    /// 由分子/分母与判据推出四态。**分母为 0 一律 <c>UNTESTED</c>，不补 0、不当作通过**。
    /// </summary>
    /// <param name="key">稳定键。</param>
    /// <param name="numerator">命中数。</param>
    /// <param name="denominator">分母。</param>
    /// <param name="target">判据。</param>
    /// <param name="gapReason">分母为 0 时解释这一维度为什么量不出来（必填，不许写"无"）。</param>
    public static Item Judge(string key, int numerator, int denominator, double target, string gapReason)
    {
        if (denominator <= 0)
            return new Item(key, target, null, numerator, 0, Status.Untested, gapReason);
        var measured = numerator / (double)denominator;
        var passed = measured + 1e-9 >= target;
        return new Item(
            key,
            target,
            measured,
            numerator,
            denominator,
            passed ? Status.Pass : Status.Fail,
            passed
                ? $"{numerator}/{denominator} = {measured:P2} >= {target:P0}"
                : $"{numerator}/{denominator} = {measured:P2} < {target:P0}");
    }

    /// <summary>
    /// 结构上不存在的维度（例如单目标副本的"非主目标 DoT"）。
    /// **理由必须写明结构原因**，否则它会变成"没做也算过"的后门。
    /// </summary>
    public static Item NotApplicable(string key, double target, string reason) =>
        new(key, target, null, 0, 0, Status.NotApplicable, reason);

    /// <summary>
    /// 整场认证是否成立：**所有必测项都 <c>PASS</c> 才算成立**。
    /// <c>UNTESTED</c> 与 <c>FAIL</c> 都让整场不成立；<c>NOT-APPLICABLE</c> 不拦（它有结构理由）。
    /// </summary>
    public static bool Certifies(IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        if (items.Count == 0)
            return false;
        for (var index = 0; index < items.Count; index++)
        {
            var status = items[index].Status;
            if (status == Status.Untested || status == Status.Fail)
                return false;
        }

        return true;
    }

    /// <summary>整场认证的总结论：<c>pass</c> / <c>fail</c> / <c>untested</c>（有必测项没量出来时优先报它）。</summary>
    public static string Verdict(IReadOnlyList<Item> items)
    {
        ArgumentNullException.ThrowIfNull(items);
        var untested = false;
        var failed = false;
        for (var index = 0; index < items.Count; index++)
        {
            if (items[index].Status == Status.Untested)
                untested = true;
            else if (items[index].Status == Status.Fail)
                failed = true;
        }

        if (untested)
            return "untested";
        return failed ? "fail" : "pass";
    }
}
