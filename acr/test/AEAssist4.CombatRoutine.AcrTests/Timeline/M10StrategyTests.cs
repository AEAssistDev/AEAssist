using System.Text.Json;
using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Tests;
using AEAssist4.Timeline.Validator.Generation.Job;
using Xunit;

namespace AEAssist4.CombatRoutine.AcrTests.Timeline;

/// <summary>从独立击杀时间戳驱动编译后的双轴。动作日志只提供时间，提交与确认账本为测试输入。</summary>
public sealed class M10StrategyTests
{
    private static readonly string Root = Path.Combine(RepositoryRoots.Find(), "config/timelines");
    private static readonly Sample[] Samples = JsonSerializer.Deserialize<Sample[]>(File.ReadAllText(Path.Combine(
        RepositoryRoots.Find(), "test/AEAssist4.CombatRoutine.AcrTests/Assets/m10s-strategy.json")), JsonSerializerOptions.Web)!;

    [Theory]
    [InlineData(true, 4)]
    [InlineData(false, 6)]
    public void ActualTimingRequiresBothFreshPersonalActionAndVisiblePrison(bool mch, int expectedHolds)
    {
        var publication = Compose(mch);
        Assert.Equal(24, Samples.Length);
        var held = 0;
        foreach (var sample in Samples)
        {
            var casts = mch ? sample.Hypercharge : sample.Paeon;
            var eligible = casts.Where(t => t - sample.P3 > (mch ? 140000 : 130000)).ToArray();
            var result = Replay(publication, sample, mch, casts);
            Assert.Equal(eligible.Length != 0, result.Begin.HasValue);
            if (result.Begin is null)
                continue;
            held++;
            Assert.Equal(Math.Max(eligible[0], sample.PrisonOn), result.Begin);
            Assert.Equal(mch ? sample.PrisonOff : sample.P4 + 47396, result.End);
            Assert.Equal(0, result.Timeouts);
        }
        Assert.Equal(expectedHolds, held);
    }

    [Theory]
    [InlineData(true)]
    [InlineData(false)]
    public void MissingEvidenceDisabledStrategyOrEarlyTransitionCannotStartAHold(bool mch)
    {
        var publication = Compose(mch);
        var s = Samples[0];
        int[] casts = [s.P3 + 144000];
        Assert.Null(Replay(publication, s, mch, []).Begin);
        Assert.Null(Replay(publication, s, mch, casts, observe: false).Begin);
        Assert.Null(Replay(publication, s, mch, casts, disable: true).Begin);
        Assert.Null(Replay(publication, s with { P4 = s.P4 - 20000 }, mch, casts).Begin);
        Assert.Null(Replay(publication, s with { PrisonOn = s.P3 + 144100, PrisonOff = s.P3 + 144400 }, mch, casts).Begin);
        var shifted = s with { P2 = s.P2 - 20000, P3 = s.P3 - 20000, P4 = s.P4 - 20000,
            PrisonOn = s.PrisonOn - 20000, PrisonOff = s.PrisonOff - 20000 };
        var result = Replay(publication, shifted, mch, [casts[0] - 20000]);
        Assert.Equal(shifted.PrisonOn, result.Begin);
        Assert.Equal(mch ? shifted.PrisonOff : shifted.P4 + 47396, result.End);
        var lost = Replay(publication, s with { PrisonOff = s.P3 + 230000, P4 = s.P3 + 225000 }, mch, casts);
        Assert.Equal(s.PrisonOn + 56000, lost.End);
        Assert.Equal(1, lost.Timeouts);
    }

    [Fact]
    public void MitigationWindowIsHalfOpenAndDoesNotReplayWhenLate()
    {
        foreach (var mch in new[] { true, false })
        {
            var publication = Compose(mch);
            foreach (var at in new[] { 77132, 77133, 78632, 78633, 90000 })
            {
                var timeline = Start(publication);
                timeline.Tick(Frame(0));
                timeline.Tick(Frame(at));
                var dispatch = timeline.DrainDispatched().ToArray();
                if (at is >= 77133 and < 78633)
                {
                    Assert.Equal(mch ? "mit.party.tactician" : "mit.party.troubadour",
                        Assert.IsType<NamedCommandInvocationAction>(Assert.Single(dispatch)).Name);
                    timeline.Tick(Frame(at + 4000));
                    Assert.Equal(1, timeline.UnconfirmedCommands);
                    Assert.Empty(timeline.DrainDispatched().ToArray());
                }
                else
                    Assert.Empty(dispatch);
            }
        }
    }

    private static TimelinePublication Compose(bool mch)
    {
        using var encounter = JsonDocument.Parse(File.ReadAllText(Path.Combine(Root, "_baseline/encounters/savage/m10s.encounter.json")));
        var schedule = TimelineScheduleReader.Read(encounter.RootElement.GetProperty("schedule"), "m10s");
        var job = mch ? "mch" : "bard";
        var strategy = File.ReadAllText(Path.Combine(Root, $"tools/specs/savage/m10s.{job}.strategy.json"));
        using var doc = JsonDocument.Parse(StrategyComposer.Compose("m10s", schedule, strategy));
        Assert.Equal(TimelineScheduleHash.Of(schedule), doc.RootElement.GetProperty("encounterHash").GetString());
        Assert.Equal(mch ? 3 : 4, doc.RootElement.GetProperty("evidence").GetProperty("bindings").GetArrayLength());
        return TimelineJobLowering.Lower(doc.RootElement, schedule, PackageSessionKey.Create("ai." + job));
    }

    private static TimelineInterpreter Start(TimelinePublication publication)
    {
        var timeline = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, timeline.Publish(publication, publication.OwnerSessionKey));
        return timeline;
    }

    private static CombatFrame Frame(int t) => new()
    {
        Header = new(t + 1000, 1, 1), Encounter = new() { InCombat = true }, Player = new() { ObjectId = 1, InCombat = true }
    };

    private static (int? Begin, int? End, int Timeouts) Replay(TimelinePublication publication, Sample s,
        bool mch, int[] casts, bool observe = true, bool disable = false)
    {
        var timeline = Start(publication);
        var at = new SortedSet<int> { 0, s.P2, s.P3, s.P4, s.PrisonOn, s.PrisonOff, s.P4 + 47396,
            s.P3 + 130131, s.P3 + 140131, s.P3 + 145131, s.P3 + 210131, s.PrisonOn + 56000 };
        at.UnionWith(casts);
        int? begin = null, end = null;
        long seq = 0;
        foreach (var t in at)
        {
            uint cast = t == s.P2 ? 46539u : t == s.P3 ? 47256u : t == s.P4 ? 46533u : 0u;
            var boss = new EntitySnapshot { ObjectId = 2, IsBoss = true, IsHostile = true, IsCasting = cast != 0, CastActionId = cast };
            var prison = new EntitySnapshot { ObjectId = 3, DataId = 19292, IsTargetable = t < s.PrisonOff };
            if (disable && t == s.P3)
                Assert.True(timeline.QueueVariableMutation("delayPrison", TimelineValue.FromBool(false)));
            var frame = Frame(t) with { Entities = observe && t >= s.PrisonOn ? new[] { boss, prison } : new[] { boss } };
            if (casts.Contains(t))
            {
                var submitted = new ExecutionHistoryEntry(++seq, new AttemptId(1, seq), null,
                    new(mch ? "hypercharge" : "armys-paeon"), mch ? 17209u : 116u, 1, null, null, t + 999,
                    ExecutionHistoryState.Submitted, ExecutionEvidenceKind.RequestAccepted);
                var confirmed = submitted with { Sequence = ++seq, State = ExecutionHistoryState.Confirmed,
                    OccurredAtMs = t + 1000, Evidence = ExecutionEvidenceKind.ActionEffect };
                frame = frame with { ExecutionHistory = new(new[] { submitted, confirmed }) };
            }
            timeline.Tick(frame);
            Assert.Empty(timeline.DrainDispatched().ToArray());
            if (timeline.ScopeHoldsBurst)
            {
                Assert.Null(end);
                begin ??= t;
            }
            else if (begin.HasValue)
                end ??= t;
        }
        Assert.False(timeline.ScopeHoldsBurst);
        return (begin, end, timeline.ScopeTimeouts);
    }

    // 只含开怪相对毫秒，不含玩家/队伍身份或原始战斗事件。
    private sealed record Sample(int P2, int P3, int P4, int PrisonOn, int PrisonOff, int[] Hypercharge, int[] Paeon);
}
