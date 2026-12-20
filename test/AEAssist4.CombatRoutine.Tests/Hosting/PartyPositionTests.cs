using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Config;
using AEAssist4.Timeline.Scripting;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 队伍位置偏好回归：职业默认与用户覆盖解析、八个可选位置的文案键，
/// 以及受控时间轴脚本逐帧读取宿主位置并能看到战斗中切换。
/// </summary>
public sealed class PartyPositionTests
{
    [Theory]
    [InlineData(JobId.Paladin, PartyPosition.MT)]
    [InlineData(JobId.DarkKnight, PartyPosition.MT)]
    [InlineData(JobId.WhiteMage, PartyPosition.H1)]
    [InlineData(JobId.Astrologian, PartyPosition.H1)]
    [InlineData(JobId.Scholar, PartyPosition.H2)]
    [InlineData(JobId.Sage, PartyPosition.H2)]
    [InlineData(JobId.Dragoon, PartyPosition.D1)]
    [InlineData(JobId.Viper, PartyPosition.D1)]
    [InlineData(JobId.Bard, PartyPosition.D3)]
    [InlineData(JobId.Dancer, PartyPosition.D3)]
    [InlineData(JobId.BlackMage, PartyPosition.D4)]
    [InlineData(JobId.Pictomancer, PartyPosition.D4)]
    public void DefaultPositionFollowsJob(JobId job, PartyPosition expected)
        => Assert.Equal(expected, PartyPositionPreferences.DefaultFor(job));

    [Fact]
    public void ResolvePrefersValidUserPreferenceAndFallsBackToJobDefault()
    {
        var settings = new CombatRoutineSettings();
        Assert.Equal(PartyPosition.MT, PartyPositionPreferences.Resolve(settings, JobId.Paladin));

        settings.PartyPositionByJob[JobId.Paladin] = PartyPosition.ST;
        Assert.Equal(PartyPosition.ST, PartyPositionPreferences.Resolve(settings, JobId.Paladin));
        Assert.Equal(PartyPosition.H1, PartyPositionPreferences.Resolve(settings, JobId.WhiteMage));

        settings.PartyPositionByJob[JobId.Paladin] = (PartyPosition)byte.MaxValue;
        Assert.Equal(PartyPosition.MT, PartyPositionPreferences.Resolve(settings, JobId.Paladin));
        Assert.Equal(PartyPosition.None, PartyPositionPreferences.Resolve(settings, null));
        Assert.Equal(PartyPosition.None, PartyPositionPreferences.Resolve(settings, JobId.Carpenter));
    }

    [Fact]
    public void SelectableOptionsCoverAllEightMarksWithDistinctLocalizationKeys()
    {
        Assert.Equal(8, PartyPositionPreferences.Options.Length);
        var keys = new string[PartyPositionPreferences.Options.Length];
        for (var i = 0; i < PartyPositionPreferences.Options.Length; i++)
        {
            var position = PartyPositionPreferences.Options[i];
            Assert.True(PartyPositionPreferences.IsSelectable(position));
            keys[i] = PartyPositionPreferences.LocKey(position);
        }

        Assert.Equal(keys.Length, keys.Distinct(StringComparer.Ordinal).Count());
        Assert.DoesNotContain(PartyPositionPreferences.LocKey(PartyPosition.None), keys);
    }

    [Fact]
    public void SetPreferencePersistsOverrideAndClearsBackToJobDefault()
    {
        var settings = new CombatRoutineSettings();

        Assert.True(PartyPositionPreferences.Set(settings, JobId.Paladin, PartyPosition.ST));
        Assert.Equal(PartyPosition.ST, PartyPositionPreferences.Resolve(settings, JobId.Paladin));
        Assert.False(PartyPositionPreferences.Set(settings, JobId.Paladin, PartyPosition.ST));

        Assert.True(PartyPositionPreferences.Set(settings, JobId.Paladin, PartyPosition.None));
        Assert.Equal(PartyPosition.MT, PartyPositionPreferences.Resolve(settings, JobId.Paladin));
        Assert.False(PartyPositionPreferences.Set(settings, JobId.Paladin, (PartyPosition)byte.MaxValue));
    }

    [Fact]
    public void TimelineScriptReadsHostPartyPositionAndSeesMidCombatChange()
    {
        const string source = """
            using AEAssist4.CombatRoutine.Contracts;

            namespace PositionScripts;

            public sealed class PositionScript : ITimelineJobScript
            {
                public void Configure(ITimelineJobPlan plan)
                {
                    plan.Phases("*");
                    plan.DeclareInt("seen_position", -1);
                    plan.OnPhaseFrame("*").Run(Capture);
                }

                private static void Capture(in CombatFrame frame, ITimelineJobContext context)
                    => context.SetInt("seen_position", (long)context.PartyPosition);
            }
            """;

        using var temp = new TemporaryDirectory("AEAssist4.PartyPositionTests");
        var path = Path.Combine(temp.Path, "Position.cs");
        File.WriteAllText(path, source);
        var compile = TimelineScriptCompiler.CompileOrLoadFromCache(
            [new TimelineScriptSource("Position.cs", path, source)],
            Path.Combine(temp.Path, ".cache"),
            cancellationToken: TestContext.Current.CancellationToken);
        Assert.True(compile.Success, string.Join(" | ", compile.Diagnostics));
        using var compiled = compile.Compiled!;
        var extraction = TimelineScriptPlanExtractor.Extract(compiled);
        Assert.True(extraction.Success, string.Join(" | ", extraction.Diagnostics));
        var plan = extraction.Plan!;
        using var host = new TimelineScriptHost(
            compiled,
            plan,
            schedule: null,
            mutationKeys: new HashSet<string>(StringComparer.Ordinal),
            commandNames: new HashSet<string>(StringComparer.Ordinal),
            hotkeyKeys: new HashSet<string>(StringComparer.Ordinal));

        var interpreter = new TimelineInterpreter();
        var owner = PackageSessionKey.Create("party-position-test");
        Assert.Equal(
            TimelineRejectionReason.None,
            interpreter.Publish(new TimelinePublication(owner, null, ["Position.cs"], plan, compiled), owner));

        host.SetPartyPosition(PartyPosition.MT);
        Tick(interpreter, host, 1_000);
        Assert.Equal((long)PartyPosition.MT, host.Variables["seen_position"].Int64);

        host.SetPartyPosition(PartyPosition.D3);
        Tick(interpreter, host, 1_100);
        Assert.Equal((long)PartyPosition.D3, host.Variables["seen_position"].Int64);
    }

    private static void Tick(TimelineInterpreter interpreter, TimelineScriptHost host, long nowMs)
    {
        var frame = default(CombatFrame) with
        {
            Header = new CombatFrameHeader(nowMs, 1, 1),
            Encounter = new EncounterSnapshot(true, Math.Max(0, nowMs - 1_000), null, 1, 1, DutyState.InProgress, 1, false, true, false, 100),
            Player = new PlayerSnapshot(1, JobId.Bard, 100, Vector3.Zero, 0f, 100_000, 100_000, 10_000, 10_000),
        };
        interpreter.Tick(in frame, null, host);
    }
}
