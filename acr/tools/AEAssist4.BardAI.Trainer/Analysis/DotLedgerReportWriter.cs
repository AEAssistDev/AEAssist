using System.Globalization;
using System.Text;

namespace AEAssist4.BardAI.Trainer.Analysis;

/// <summary>
/// `analyze dot-ledger` 的控制台报告：账平残差、重复计价检查、逐拍 Δ vs 生产 `RefreshSlotGain`。
/// <para>全部数字用不变文化格式化，且不打墙钟：同一条命令两次运行的输出逐位相同。</para>
/// </summary>
internal static class DotLedgerReportWriter
{
    private const string Number = "0.000";
    private const string SignedNumber = "+0.000;-0.000;0.000";

    /// <summary>打整份报告。</summary>
    /// <param name="report">报告。</param>
    /// <param name="maxBeats">每场最多打几拍；0 = 全打。</param>
    internal static void Print(DotLedgerReport report, int maxBeats)
    {
        var builder = new StringBuilder(32 * 1024);
        builder.AppendLine("analyze dot-ledger — per-tick DoT ledger vs production RefreshSlotGain (read-only)");
        builder.Append("horizon=").Append(Num(report.HorizonMs, "0")).Append("ms allowResearch=")
            .Append(report.AllowResearch ? "yes" : "no").AppendLine();
        builder.AppendLine(
            "legend: ledger=ticks booked by the projection, world=ticks settled by DamageLog(IsDot), dup=ticks booked more than once (must be 0),");
        builder.AppendLine(
            "        gap=sum over matched ticks of (model multiplier - world snapshot multiplier) x potency, marg=CodeMarginal (production), margD=marg after swapping RefreshSlotGain for delta.");

        foreach (var scenario in report.Scenarios)
            AppendScenario(builder, scenario, maxBeats);

        builder.AppendLine("notes:");
        foreach (var note in report.Notes)
            builder.Append("  - ").AppendLine(note);

        Console.Out.Write(builder.ToString());
    }

    private static void AppendScenario(StringBuilder builder, DotLedgerScenarioReport scenario, int maxBeats)
    {
        var balance = scenario.Balance;
        builder.AppendLine();
        builder.Append('[').Append(scenario.Name).Append("] duration=").Append(Num(scenario.DurationMs, "0"))
            .Append("ms tick=").Append(Num(scenario.TickMs, "0")).Append("ms phase=").Append(Num(scenario.TickPhaseMs, "0"))
            .Append("ms partyWindowStart=").Append(Num(scenario.PartyWindowStartMs, "0"))
            .Append("ms schedule=").Append(scenario.HasSchedule ? "yes" : "no")
            .Append(" sampledSteps=").Append(Num(scenario.SampledSteps, "0")).AppendLine();

        builder.AppendLine("  balance");
        foreach (var line in balance.Lines)
        {
            builder.Append("    ").Append(line.Status.PadRight(7)).Append('(').Append(Num(line.StatusId, "0")).Append("): ")
                .Append("instances=").Append(Num(line.Instances, "0"))
                .Append(" ledger=").Append(Num(line.LedgerTicks, "0"))
                .Append(" world=").Append(Num(line.WorldTicks, "0"))
                .Append(" matched=").Append(Num(line.MatchedTicks, "0"))
                .Append(" ledgerOnly=").Append(Num(line.LedgerOnlyTicks, "0"))
                .Append(" worldOnly=").Append(Num(line.WorldOnlyTicks, "0"))
                .Append(" windowSkip=").Append(Num(line.WindowSkippedTicks, "0"))
                .Append(" beyondEnd=").Append(Num(line.BeyondFightEndTicks, "0"))
                .Append(" overflow=").Append(Num(line.OverflowTicks, "0"))
                .Append(" dup=").Append(Num(line.DuplicateTicks, "0"))
                .Append(" maxBookings=").Append(Num(line.MaxBookings, "0"))
                .Append(" noCutWouldDup=").Append(Num(line.NoCutDuplicateTicks, "0")).AppendLine();

            builder.Append("            weighted ledger=").Append(Num(line.LedgerWeighted))
                .Append(" world=").Append(Num(line.WorldWeighted))
                .Append(" residual=").Append(Signed(line.Residual))
                .Append(" skipW=").Append(Signed(line.WindowSkippedWeight))
                .Append(" residualNet=").Append(Signed(line.Residual - line.WindowSkippedWeight))
                .Append(" gap=").Append(Signed(line.MultiplierGap))
                .Append(" potency ledger=").Append(Num(line.LedgerPotency, "0.0"))
                .Append(" world=").Append(Num(line.WorldPotency, "0.0"))
                .Append(" sampled=").Append(Num(line.SampledInstances, "0"))
                .Append(" unsampled=").Append(Num(line.UnsampledInstances, "0"))
                .Append(" unweighted=").Append(Num(line.UnweightedWorldTicks, "0"))
                .Append(" mismatch=").Append(Num(line.MultiplierMismatchInstances, "0")).AppendLine();
        }

        var ledgerWeighted = 0d;
        var skippedWeight = 0d;
        foreach (var line in balance.Lines)
        {
            ledgerWeighted += line.LedgerWeighted;
            skippedWeight += line.WindowSkippedWeight;
        }

        builder.Append("    totals : logTicks=").Append(Num(balance.LogDotTicks, "0"))
            .Append(" duplicateTicks=").Append(Num(balance.DuplicateTicks, "0"))
            .Append(" maxBookings=").Append(Num(balance.MaxBookings, "0"))
            .Append(" ledgerWeighted=").Append(Num(ledgerWeighted))
            .Append(" worldWeighted=").Append(Num(balance.LogWeightedDotPotency))
            .Append(" worldAggregate=").Append(Num(balance.WorldWeightedDotPotency))
            .Append(" aggregateDiff=").Append(Signed(ledgerWeighted - balance.WorldWeightedDotPotency))
            .Append(" skipW=").Append(Signed(skippedWeight))
            .Append(" residualNet=").Append(Signed(ledgerWeighted - balance.WorldWeightedDotPotency - skippedWeight))
            .AppendLine();

        var beats = scenario.Beats;
        builder.Append("  beats: ").Append(Num(beats.Count, "0"))
            .Append(" refreshable, ").Append(Num(Count(beats, static beat => beat.JawsInDomain), "0"))
            .Append(" inDomain, ").Append(Num(Count(beats, static beat => beat.InPartyWindow), "0"))
            .Append(" inPartyWindow, ").Append(Num(Count(beats, static beat => beat.WouldFlip), "0"))
            .Append(" wouldFlip").AppendLine();

        var printed = 0;
        foreach (var beat in beats)
        {
            if (maxBeats > 0 && printed >= maxBeats)
                break;
            printed++;
            AppendBeat(builder, beat);
        }

        if (maxBeats > 0 && beats.Count > printed)
            builder.Append("    ... ").Append(Num(beats.Count - printed, "0")).AppendLine(" more beats (raise --max-beats)");

        var inWindow = beats.Where(static beat => beat.InPartyWindow).ToArray();
        if (inWindow.Length > 0)
        {
            builder.AppendLine("  inPartyWindow detail (the beats the owner formula calls 'inside the window')");
            foreach (var beat in inWindow)
            {
                AppendDot(builder, beat, beat.Caustic);
                AppendDot(builder, beat, beat.Storm);
            }
        }

        var flips = beats.Where(static beat => beat.WouldFlip).ToArray();
        builder.Append("  verdict: duplicatePricing=")
            .Append(balance.DuplicateTicks == 0 && balance.MaxBookings == 1 ? "ok (every tick booked exactly once)" : "BROKEN")
            .Append("; worldOnly=").Append(Num(balance.Lines.Sum(static line => line.WorldOnlyTicks), "0"))
            .Append("; flips=").Append(flips.Length == 0 ? "none" : string.Join(",", flips.Select(static beat => Num(beat.NowMs, "0"))))
            .AppendLine();
    }

    private static void AppendBeat(StringBuilder builder, DotLedgerBeat beat)
    {
        builder.Append("    t=").Append(Num(beat.NowMs, "0"))
            .Append(" gate=").Append(beat.Gate)
            .Append(" pick=").Append(beat.Pick)
            .Append(" win=").Append(beat.InPartyWindow ? "1" : "0")
            .Append(" burst=").Append(beat.InBurst ? "1" : "0")
            .Append(" m=").Append(Num(beat.MultiplierNow))
            .Append(" exp=").Append(Num(beat.ExpectedFactor))
            .Append(" Vref=").Append(Num(beat.Caustic.VRefresh + beat.Storm.VRefresh))
            .Append(" Vwait=").Append(Num(beat.Caustic.VWait + beat.Storm.VWait))
            .Append(" d=").Append(Signed(beat.DeltaRaw))
            .Append(" dr=").Append(Signed(beat.DeltaRated))
            .Append(" rsgC=").Append(Signed(beat.Caustic.ProductionGain))
            .Append(" rsgS=").Append(Signed(beat.Storm.ProductionGain))
            .Append(" rsg=").Append(Signed(beat.ProductionGain))
            .Append(" jaws=").Append(Signed(beat.JawsCandidateGain))
            .Append(" filler=").Append(Signed(beat.FillerGain))
            .Append(" marg=").Append(Signed(beat.CodeMarginal))
            .Append(" margD=").Append(Signed(beat.MarginAfterSwap))
            .Append(" ijRes=").Append(Signed(beat.IjResidual))
            .Append(" flip=").Append(beat.WouldFlip ? "yes" : "no")
            .AppendLine();
    }

    private static void AppendDot(StringBuilder builder, DotLedgerBeat beat, DotLedgerDotDelta dot)
    {
        builder.Append("    t=").Append(Num(beat.NowMs, "0")).Append(' ').Append(dot.Status.PadRight(7))
            .Append(" present=").Append(dot.Present ? "1" : "0")
            .Append(" ticks=").Append(Num(dot.RefreshTicks, "0")).Append('/').Append(Num(dot.WaitTicks, "0"))
            .Append(" Vref=").Append(Num(dot.VRefresh))
            .Append(" Vwait=").Append(Num(dot.VWait))
            .Append(" d=").Append(Signed(dot.DeltaRaw))
            .Append(" dr=").Append(Signed(dot.DeltaRated))
            .Append(" mRef=").Append(Num(dot.MultiplierRefresh))
            .Append(" mWait=").Append(Num(dot.MultiplierWait))
            .Append(" rsg=").Append(Signed(dot.ProductionGain))
            .Append(" margD=").Append(Signed(beat.MarginAfterSwap))
            .AppendLine();
    }

    private static int Count(IReadOnlyList<DotLedgerBeat> beats, Func<DotLedgerBeat, bool> predicate)
    {
        var count = 0;
        for (var index = 0; index < beats.Count; index++)
            if (predicate(beats[index]))
                count++;
        return count;
    }

    private static string Num(long value, string format) => value.ToString(format, CultureInfo.InvariantCulture);

    private static string Num(double value, string format = Number) =>
        double.IsNaN(value) ? "-" : value.ToString(format, CultureInfo.InvariantCulture);

    private static string Signed(double value) =>
        double.IsNaN(value) ? "-" : value.ToString(SignedNumber, CultureInfo.InvariantCulture);
}
