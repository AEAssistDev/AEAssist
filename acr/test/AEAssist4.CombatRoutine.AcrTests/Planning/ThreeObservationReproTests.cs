using System.Linq;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist4.BardAI.Trainer;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Planning;

// Diagnostic only: reproduce the three real-machine observations on the offline
// runway before any production change. The trainer arm has no callback context,
// so the opener expectation must be supplied explicitly through BardPolicyOptions
// (production only maps BardAiSettings.Opener to the target GCD; it declares no fixed plan).
//
// Observations (Log-2026111109.log, pre-D28 build):
//   1. party buffs did not cluster around the third GCD;
//   2. the first 120 s only ever single-refreshed DoTs, iron-jaws never fired;
//   3. a song came after several party buffs.
public sealed class ThreeObservationReproTests(ITestOutputHelper output)
{
    static ThreeObservationReproTests() => TrainingWorld.Configure(allowResearch: true);

    private const uint RagingStrikes = 101;
    private const uint BattleVoice = 118;
    private const uint RadiantFinale = 25785;
    private const uint Barrage = 107;
    private const uint WanderersMinuet = 3559;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;
    private const uint CausticBite = 7406;
    private const uint Stormbite = 7407;
    private const uint IronJaws = 3560;

    private const long FirstCycleMs = 120_000;
    private const long OneGcdMs = 2_500;

    private static readonly uint[] PartyBuffs = [RagingStrikes, BattleVoice, RadiantFinale];
    private static readonly uint[] Songs = [WanderersMinuet, MagesBallad, ArmysPaeon];

    [Theory]
    [InlineData(0)]
    [InlineData(3)]
    public void DumpOpenerShape(byte targetBurstGcd)
    {
        var policy = BardPolicy.Create(new BardPolicyOptions { OpenerTargetBurstGcd = targetBurstGcd });
        var result = new BardEpisodeRunner(policy)
            .Run(new EpisodeOptions(DurationMs: 150_000), EpisodeScenario.Free);
        var trace = result.Trace;

        var gcds = trace.Where(entry => entry.IsGcd).Select(entry => entry.AtMs).ToArray();
        var firstActions = trace.Take(16)
            .Select(entry => $"{entry.ActionId}@{entry.AtMs}{(entry.IsGcd ? "G" : "o")}");
        var partyBuffTimes = PartyBuffs
            .Select(id => (id, at: trace.FirstOrDefault(entry => entry.ActionId == id).AtMs))
            .ToArray();
        var firstSong = trace.FirstOrDefault(entry => Songs.Contains(entry.ActionId));
        var firstPartyBuff = trace.FirstOrDefault(entry => PartyBuffs.Contains(entry.ActionId));
        var causticFirst = trace.FirstOrDefault(entry => entry.ActionId == CausticBite);
        var stormFirst = trace.FirstOrDefault(entry => entry.ActionId == Stormbite);
        var ironJawsFirstCycle = trace.Count(entry => entry.ActionId == IronJaws && entry.AtMs <= FirstCycleMs);
        var ironJawsTotal = trace.Count(entry => entry.ActionId == IronJaws);

        output.WriteLine($"target={targetBurstGcd} potency={result.TotalPotency} objective={result.ObjectiveValue:F1} " +
                         $"trace={trace.Count} gcds={gcds.Length}");
        output.WriteLine($"target={targetBurstGcd} first=[{string.Join(",", firstActions)}]");
        output.WriteLine($"target={targetBurstGcd} gcdTimes=[{string.Join(",", gcds.Take(12))}]");
        output.WriteLine($"target={targetBurstGcd} partyBuffs=[{string.Join(",", partyBuffTimes.Select(x => $"{x.id}@{x.at}"))}] " +
                         $"ordinals=[{string.Join(",", partyBuffTimes.Select(x => OrdinalOf(gcds, x.at)))}]");
        output.WriteLine($"target={targetBurstGcd} firstSong={firstSong.ActionId}@{firstSong.AtMs} " +
                         $"firstPartyBuff={firstPartyBuff.ActionId}@{firstPartyBuff.AtMs} " +
                         $"songBeforeBuff={firstSong.AtMs > 0 && firstSong.AtMs <= firstPartyBuff.AtMs}");
        output.WriteLine($"target={targetBurstGcd} causticFirst={causticFirst.AtMs} stormFirst={stormFirst.AtMs} " +
                         $"dotPhaseDiff={System.Math.Abs(causticFirst.AtMs - stormFirst.AtMs)} " +
                         $"ironJawsFirstCycle={ironJawsFirstCycle} ironJawsTotal={ironJawsTotal}");
        output.WriteLine($"target={targetBurstGcd} ironJawsTimes=[{string.Join(",", trace.Where(e => e.ActionId == IronJaws).Select(e => e.AtMs))}]");
        output.WriteLine($"target={targetBurstGcd} dotRefreshTimes=[{string.Join(",", trace.Where(e => e.ActionId is CausticBite or Stormbite or IronJaws).Select(e => $"{e.ActionId}@{e.AtMs}").Take(24))}]");

        Assert.True(trace.Count > 0, "the offline runway must produce a trace");
    }

    // Which GCD slot the action at atMs belongs to (1-based); 0 when it is before the first GCD.
    private static int OrdinalOf(long[] gcdTimes, long atMs)
    {
        var ordinal = 0;
        foreach (var gcd in gcdTimes)
        {
            if (gcd > atMs)
                break;
            ordinal++;
        }
        return ordinal;
    }
}
