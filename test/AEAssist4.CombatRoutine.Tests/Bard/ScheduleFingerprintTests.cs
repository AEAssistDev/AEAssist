using AEAssist.ACR.BardAI.Policy;
using AEAssist4.BardAI.Trainer.Scenario;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 排班指纹：同一个排班必须给同一串，任何一个可调项动一个字都必须换一串。
///
/// <para>
/// 它不是"版本号"，所以这里不钉死某个哈希值——钉死了就会在每次正当调参时要求改测试。
/// 钉的是三条性质：确定性、逐项敏感、与训练器宿主实际跑的那份排班一致。
/// </para>
/// </summary>
public class ScheduleFingerprintTests
{
    [Fact]
    public void TheSamePlanAlwaysGivesTheSameLowercaseHex()
    {
        var first = ScheduleFingerprint.Of(SchedulePlan.Default, BardPolicyParameters.Default);
        var second = ScheduleFingerprint.Of(SchedulePlan.Default, BardPolicyParameters.Default);

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.Equal(first.ToLowerInvariant(), first);
        Assert.All(first, character => Assert.True(character is >= '0' and <= '9' or >= 'a' and <= 'f'));
    }

    // 每一项都是"可调面"的一部分：改了它而指纹不变，报告就分不清两次读数差在哪。
    [Fact]
    public void EveryTunableFieldChangesTheFingerprint()
    {
        var baseline = ScheduleFingerprint.Of(SchedulePlan.Default, BardPolicyParameters.Default);

        var songLead = SchedulePlan.Default with
        {
            SongAxis = [new SongAxisStep(3_559, 2_100), .. SchedulePlan.Default.SongAxis.Skip(1)],
        };
        var burstOffset = SchedulePlan.Default with
        {
            BurstHead = [new BurstHeadStep(101, 1), .. SchedulePlan.Default.BurstHead.Skip(1)],
        };
        var apex = SchedulePlan.Default with { ApexHold = new ApexHoldStep(16_496, 9_000, 12_000) };
        var headHoldRemoved = SchedulePlan.Default with { BurstHeadHold = [] };
        var empty = SchedulePlan.Empty;

        Assert.NotEqual(baseline, ScheduleFingerprint.Of(songLead, BardPolicyParameters.Default));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(burstOffset, BardPolicyParameters.Default));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(apex, BardPolicyParameters.Default));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(headHoldRemoved, BardPolicyParameters.Default));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(empty, BardPolicyParameters.Default));

        var fasterCut = BardPolicyParameters.Default with { SongCutWeaveLeadMs = 900 };
        var longerGrace = BardPolicyParameters.Default with { BurstStepSkipGraceMs = 6_000 };
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(SchedulePlan.Default, fasterCut));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(SchedulePlan.Default, longerGrace));
    }

    // 顺序是排班的一部分：把两首歌对调是另一套策略，指纹必须跟着变。
    [Fact]
    public void SongOrderIsPartOfTheFingerprint()
    {
        var swapped = SchedulePlan.Default with
        {
            SongAxis =
            [
                SchedulePlan.Default.SongAxis[1],
                SchedulePlan.Default.SongAxis[0],
                SchedulePlan.Default.SongAxis[2],
            ],
        };

        Assert.NotEqual(
            ScheduleFingerprint.Of(SchedulePlan.Default, BardPolicyParameters.Default),
            ScheduleFingerprint.Of(swapped, BardPolicyParameters.Default));
    }

    // 报告里写的指纹必须是**实际跑的那一份**：场景宿主拿的也是出厂排班，两边对不上就是装配 bug。
    [Fact]
    public void TheScenarioHostRunsTheProductionDefaultPlan()
    {
        Assert.Equal(ScheduleFingerprint.ProductionDefault, RoutineHost.ScheduleHash);
        Assert.Equal(BardPolicyParameters.Default.SongCutWeaveLeadMs, RoutineHost.Parameters.SongCutWeaveLeadMs);
        Assert.Equal(BardPolicyParameters.Default.BurstStepSkipGraceMs, RoutineHost.Parameters.BurstStepSkipGraceMs);
    }

    // 指纹靠"每项一行、字段空一格"消歧：同一串原文既要不随区域设置变，也要能看出差在哪一行。
    [Fact]
    public void TheCanonicalTextNamesEveryRow()
    {
        var text = ScheduleFingerprint.CanonicalText(SchedulePlan.Default, BardPolicyParameters.Default);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("schedule-v2", lines[0]);
        Assert.Equal(3, lines.Count(line => line.StartsWith("song ", StringComparison.Ordinal)));
        Assert.Equal(4, lines.Count(line => line.StartsWith("burst ", StringComparison.Ordinal)));
        Assert.Equal(1, lines.Count(line => line.StartsWith("apex ", StringComparison.Ordinal)));
        Assert.Equal(1, lines.Count(line => line.StartsWith("head-hold ", StringComparison.Ordinal)));
        Assert.Contains("song-cut-weave-lead 800\n", text, StringComparison.Ordinal);
        Assert.Contains("burst-step-skip-grace 5000\n", text, StringComparison.Ordinal);
    }

    // 条件化的备用值也是可调面：不写进指纹，报告就分不清"条件化没生效"和"备用值没给"。
    [Fact]
    public void ConditionalFallbacksArePartOfTheFingerprint()
    {
        var baseline = ScheduleFingerprint.Of(SchedulePlan.Default, BardPolicyParameters.Default);

        var otherSlot = SchedulePlan.Default with
        {
            BurstHead =
            [
                new BurstHeadStep(101, 0),
                new BurstHeadStep(118, 3, 2),
                .. SchedulePlan.Default.BurstHead.Skip(2),
            ],
        };
        var otherThreshold = SchedulePlan.Default with
        {
            ApexHold = new ApexHoldStep(16_496, 16_000, 20_000, 8_000, 11_000),
        };
        var noFallbacks = SchedulePlan.Default with
        {
            BurstHead =
            [
                new BurstHeadStep(101, 0),
                new BurstHeadStep(118, 3),
                .. SchedulePlan.Default.BurstHead.Skip(2),
            ],
            ApexHold = new ApexHoldStep(16_496, 16_000, 20_000),
        };

        Assert.NotEqual(baseline, ScheduleFingerprint.Of(otherSlot, BardPolicyParameters.Default));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(otherThreshold, BardPolicyParameters.Default));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(noFallbacks, BardPolicyParameters.Default));

        // 缺省（null）写成 `-`，与"备用值恰好等于原值"不会混成同一串。
        var text = ScheduleFingerprint.CanonicalText(noFallbacks, BardPolicyParameters.Default);
        Assert.Contains("burst 118 3 -\n", text, StringComparison.Ordinal);
        Assert.Contains("apex 16496 16000 20000 - -\n", text, StringComparison.Ordinal);
    }
}
