namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// 一场的汇总：决策点数、窗内/账面为正/实际刷新的次数、账面与选择的一致率、①②a 与 ②b 的差距、
/// ① 去掉折现前后的符号翻转数。所有计数都从 <see cref="DotRefreshRow"/> 现算，不另存一份账。
/// </summary>
internal sealed class DotRefreshStats
{
    /// <summary>决策点数（一次施放一行）。</summary>
    public required int Rows { get; init; }

    /// <summary>策略给的决策点（有候选域）。</summary>
    public required int PolicyRows { get; init; }

    /// <summary>强制续期（BardSafetyPolicy）。</summary>
    public required int ForcedRows { get; init; }

    /// <summary>排班续期（窗尾）。</summary>
    public required int ScheduledRows { get; init; }

    /// <summary>伶牙俐齿当拍在候选域里（「这一拍可刷」）的决策点数。</summary>
    public required int JawsRows { get; init; }

    /// <summary>定了 GCD、但伶牙俐齿当拍不在域里的拍数（没得选的那些拍）。</summary>
    public required int JawsAbsentRows { get; init; }

    /// <summary>策略给的、且伶牙俐齿在域里的拍数（一致率的分母）。</summary>
    public required int PolicyJawsRows { get; init; }

    /// <summary>支援窗内、伶牙俐齿在域里的拍数。</summary>
    public required int InWindowJawsRows { get; init; }

    /// <summary>支援窗内、伶牙俐齿不在域里的拍数。</summary>
    public required int InWindowJawsAbsentRows { get; init; }

    /// <summary>支援窗内的决策点。</summary>
    public required int InWindowRows { get; init; }

    /// <summary>支援窗内且 ①+②a−③ &gt; 0 的决策点。</summary>
    public required int InWindowPositiveA { get; init; }

    /// <summary>支援窗内且 ①+②b−③ &gt; 0 的决策点。</summary>
    public required int InWindowPositiveB { get; init; }

    /// <summary>支援窗内实际刷新的次数。</summary>
    public required int InWindowRefreshed { get; init; }

    /// <summary>全场 ①+②a−③ &gt; 0 的决策点。</summary>
    public required int PositiveA { get; init; }

    /// <summary>全场 ①+②b−③ &gt; 0 的决策点。</summary>
    public required int PositiveB { get; init; }

    /// <summary>全场代码口径为正的决策点。</summary>
    public required int PositiveCode { get; init; }

    /// <summary>全场 ①+②a−③+自身直伤 为正的决策点。</summary>
    public required int PositiveANet { get; init; }

    /// <summary>全场 ①+②b−③+自身直伤 为正的决策点。</summary>
    public required int PositiveBNet { get; init; }

    /// <summary>支援窗内 ①+②a−③+自身直伤 为正的决策点。</summary>
    public required int InWindowPositiveANet { get; init; }

    /// <summary>全场实际刷新的次数。</summary>
    public required int Refreshed { get; init; }

    /// <summary>策略决策点里「账面符号 = 实际选择」的条数（口径 A）。</summary>
    public required int AgreeA { get; init; }

    /// <summary>同口径、②b。</summary>
    public required int AgreeB { get; init; }

    /// <summary>策略决策点里「净账（含自身直伤）符号 = 实际选择」的条数。</summary>
    public required int AgreeANet { get; init; }

    /// <summary>同口径、代码合计。</summary>
    public required int AgreeCode { get; init; }

    /// <summary>账面（A）说该刷、实际没刷的条数。</summary>
    public required int MissedRefreshA { get; init; }

    /// <summary>账面（A）说不该刷、实际刷了的条数。</summary>
    public required int SurplusRefreshA { get; init; }

    /// <summary>净账（含 IJ 自身直伤）说该刷、实际没刷的条数。</summary>
    public required int MissedRefreshANet { get; init; }

    /// <summary>净账（含 IJ 自身直伤）说不该刷、实际刷了的条数。</summary>
    public required int SurplusRefreshANet { get; init; }

    /// <summary>快照倍率未知、账面定不出价的条数。</summary>
    public required int UnknownRows { get; init; }

    /// <summary>Σ①。</summary>
    public required double SumFirst { get; init; }

    /// <summary>Σ②a。</summary>
    public required double SumSecondA { get; init; }

    /// <summary>Σ②b。</summary>
    public required double SumSecondB { get; init; }

    /// <summary>Σ③。</summary>
    public required double SumThird { get; init; }

    /// <summary>Σ(①+②a−③)。</summary>
    public required double SumTotalA { get; init; }

    /// <summary>Σ(①+②b−③)。</summary>
    public required double SumTotalB { get; init; }

    /// <summary>Σ(①c+②a_c−③c)。</summary>
    public required double SumTotalCode { get; init; }

    /// <summary>Σ(①+②a−③+自身直伤)。</summary>
    public required double SumTotalANet { get; init; }

    /// <summary>Σ(①+②b−③+自身直伤)。</summary>
    public required double SumTotalBNet { get; init; }

    /// <summary>Σ①（代码口径，含折现）。</summary>
    public required double SumFirstCode { get; init; }

    /// <summary>平均 |②a−②b|。</summary>
    public required double MeanAbsSecondDelta { get; init; }

    /// <summary>最大 |②a−②b|。</summary>
    public required double MaxAbsSecondDelta { get; init; }

    /// <summary>① 去掉折现后合计的符号翻转条数（A 与代码口径不同侧）。</summary>
    public required int SignFlipCodeVsOwner { get; init; }

    /// <summary>从逐行账现算一份汇总。</summary>
    internal static DotRefreshStats From(IReadOnlyList<DotRefreshRow> rows)
    {
        var policyRows = 0;
        var forced = 0;
        var scheduled = 0;
        var inWindow = 0;
        var jawsRows = 0;
        var jawsAbsent = 0;
        var policyJawsRows = 0;
        var inWindowJaws = 0;
        var inWindowJawsAbsent = 0;
        var inWindowPositiveA = 0;
        var inWindowPositiveB = 0;
        var inWindowRefreshed = 0;
        var positiveA = 0;
        var positiveB = 0;
        var positiveCode = 0;
        var positiveANet = 0;
        var positiveBNet = 0;
        var inWindowPositiveANet = 0;
        var agreeANet = 0;
        var refreshed = 0;
        var agreeA = 0;
        var agreeB = 0;
        var agreeCode = 0;
        var missed = 0;
        var surplus = 0;
        var missedNet = 0;
        var surplusNet = 0;
        var unknown = 0;
        var signFlip = 0;
        var sumFirst = 0d;
        var sumSecondA = 0d;
        var sumSecondB = 0d;
        var sumThird = 0d;
        var sumTotalA = 0d;
        var sumTotalB = 0d;
        var sumTotalCode = 0d;
        var sumTotalANet = 0d;
        var sumTotalBNet = 0d;
        var sumFirstCode = 0d;
        var sumAbsDelta = 0d;
        var maxAbsDelta = 0d;

        foreach (var row in rows)
        {
            if (row.Gate == "policy")
                policyRows++;
            else if (row.Gate == "safety")
                forced++;
            else
                scheduled++;

            if ((row.Caustic.Present && !row.Caustic.Known) || (row.Storm.Present && !row.Storm.Known))
                unknown++;

            if (row.JawsInDomain)
                jawsRows++;
            else
                jawsAbsent++;

            if (row.InPartyWindow)
            {
                if (row.JawsInDomain)
                    inWindowJaws++;
                else
                    inWindowJawsAbsent++;
                inWindow++;
                if (row.TotalA > 0)
                    inWindowPositiveA++;
                if (row.TotalB > 0)
                    inWindowPositiveB++;
                if (row.TotalANet > 0)
                    inWindowPositiveANet++;
                if (row.Refreshed)
                    inWindowRefreshed++;
            }

            if (row.TotalA > 0)
                positiveA++;
            if (row.TotalB > 0)
                positiveB++;
            if (row.TotalCode > 0)
                positiveCode++;
            if (row.TotalANet > 0)
                positiveANet++;
            if (row.TotalBNet > 0)
                positiveBNet++;
            if (row.Refreshed)
                refreshed++;

            var secondDelta = Math.Abs(
                row.Caustic.SecondTermA + row.Storm.SecondTermA - row.Caustic.SecondTermB - row.Storm.SecondTermB);
            sumAbsDelta += secondDelta;
            maxAbsDelta = Math.Max(maxAbsDelta, secondDelta);

            sumFirst += row.Caustic.FirstTerm + row.Storm.FirstTerm;
            sumSecondA += row.Caustic.SecondTermA + row.Storm.SecondTermA;
            sumSecondB += row.Caustic.SecondTermB + row.Storm.SecondTermB;
            sumThird += row.ThirdTerm;
            sumTotalA += row.TotalA;
            sumTotalB += row.TotalB;
            sumTotalANet += row.TotalANet;
            sumTotalBNet += row.TotalBNet;
            sumTotalCode += row.TotalCode;
            sumFirstCode += row.Caustic.FirstTermCode + row.Storm.FirstTermCode;

            if (Sign(row.TotalA) != 0 && Sign(row.TotalCode) != 0 && Sign(row.TotalA) != Sign(row.TotalCode))
                signFlip++;

            if (row.Gate != "policy" || !row.JawsInDomain)
                continue;

            policyJawsRows++;

            var bookA = row.TotalA > 0;
            var bookB = row.TotalB > 0;
            var bookCode = row.TotalCode > 0;
            if (bookA == row.Refreshed)
                agreeA++;
            else if (bookA)
                missed++;
            else
                surplus++;
            if (bookB == row.Refreshed)
                agreeB++;
            var bookANet = row.TotalANet > 0;
            if (bookANet == row.Refreshed)
                agreeANet++;
            else if (bookANet)
                missedNet++;
            else
                surplusNet++;
            if (bookCode == row.Refreshed)
                agreeCode++;
        }

        return new DotRefreshStats
        {
            Rows = rows.Count,
            PolicyRows = policyRows,
            ForcedRows = forced,
            ScheduledRows = scheduled,
            JawsRows = jawsRows,
            JawsAbsentRows = jawsAbsent,
            PolicyJawsRows = policyJawsRows,
            InWindowJawsRows = inWindowJaws,
            InWindowJawsAbsentRows = inWindowJawsAbsent,
            InWindowRows = inWindow,
            InWindowPositiveA = inWindowPositiveA,
            InWindowPositiveB = inWindowPositiveB,
            InWindowRefreshed = inWindowRefreshed,
            PositiveA = positiveA,
            PositiveB = positiveB,
            PositiveCode = positiveCode,
            PositiveANet = positiveANet,
            PositiveBNet = positiveBNet,
            InWindowPositiveANet = inWindowPositiveANet,
            AgreeANet = agreeANet,
            Refreshed = refreshed,
            AgreeA = agreeA,
            AgreeB = agreeB,
            AgreeCode = agreeCode,
            MissedRefreshA = missed,
            SurplusRefreshA = surplus,
            MissedRefreshANet = missedNet,
            SurplusRefreshANet = surplusNet,
            UnknownRows = unknown,
            SumFirst = sumFirst,
            SumSecondA = sumSecondA,
            SumSecondB = sumSecondB,
            SumThird = sumThird,
            SumTotalA = sumTotalA,
            SumTotalB = sumTotalB,
            SumTotalCode = sumTotalCode,
            SumTotalANet = sumTotalANet,
            SumTotalBNet = sumTotalBNet,
            SumFirstCode = sumFirstCode,
            MeanAbsSecondDelta = rows.Count == 0 ? 0 : sumAbsDelta / rows.Count,
            MaxAbsSecondDelta = maxAbsDelta,
            SignFlipCodeVsOwner = signFlip,
        };
    }

    private static int Sign(double value) => value > 1e-6 ? 1 : value < -1e-6 ? -1 : 0;
}
