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
        var slowerRetry = BardPolicyParameters.Default with { SongCutRetryMs = 1_500 };
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(SchedulePlan.Default, fasterCut));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(SchedulePlan.Default, longerGrace));
        Assert.NotEqual(baseline, ScheduleFingerprint.Of(SchedulePlan.Default, slowerRetry));
    }

    // 织入格是窗头项的第二个可调轴，但默认 0 时**不占字节**：加维之前的出厂指纹必须逐字节还能对上，
    // 快照里也不许冒出 `weaveSlot: 0`——否则每份旧快照都要重生一次才能跑配对。
    [Fact]
    public void TheWeaveSlotRowAppearsOnlyWhenItIsNotZero()
    {
        var parameters = BardPolicyParameters.Default;
        var baseline = ScheduleFingerprint.CanonicalText(SchedulePlan.Default, parameters);

        var explicitZero = SchedulePlan.Default with
        {
            BurstHead = [.. SchedulePlan.Default.BurstHead.Select(step => step with { WeaveSlot = 0 })],
        };
        Assert.Equal(baseline, ScheduleFingerprint.CanonicalText(explicitZero, parameters));

        var secondSlot = SchedulePlan.Default with
        {
            BurstHead =
            [
                SchedulePlan.Default.BurstHead[0] with { WeaveSlot = 1 },
                .. SchedulePlan.Default.BurstHead.Skip(1),
            ],
        };
        var secondText = ScheduleFingerprint.CanonicalText(secondSlot, parameters);
        Assert.NotEqual(baseline, secondText);
        Assert.Contains(" weave 1\n", secondText, StringComparison.Ordinal);

        // 行数不变：织入格是同一行的**续写**，不是新开一行。
        Assert.Equal(
            baseline.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length,
            secondText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);
    }

    // 快照是配对的输入：织入格必须能存能读，而默认值 0 不进 JSON（旧文件的语义不许漂）。
    [Fact]
    public void TheSnapshotRoundTripsTheWeaveSlot()
    {
        var json = PolicySnapshot.Serialize(PolicyAssembly.Default);
        Assert.DoesNotContain("weaveSlot", json, StringComparison.Ordinal);

        var slotOne = PolicyAssembly.Default with
        {
            Plan = PolicyAssembly.Default.Plan with
            {
                BurstHead =
                [
                    PolicyAssembly.Default.Plan.BurstHead[0] with { WeaveSlot = 1 },
                    .. PolicyAssembly.Default.Plan.BurstHead.Skip(1),
                ],
            },
        };
        var roundTripped = PolicySnapshot.Parse(PolicySnapshot.Serialize(slotOne), "test");
        Assert.Equal(
            slotOne.Plan.BurstHead.Select(static step => (step.ActionId, step.GcdOffset, step.WeaveSlot)),
            roundTripped.Plan.BurstHead.Select(static step => (step.ActionId, step.GcdOffset, step.WeaveSlot)));
        Assert.Equal(slotOne.Hash, roundTripped.Hash);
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
        Assert.Contains("song-cut-retry 1000\n", text, StringComparison.Ordinal);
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

    // 两个措施面开关只在打开时各占一行。默认关着时原文必须还是那 13 行（逐字节不变），
    // 打开时必须换指纹——否则配对复核会把"换了策略"读成"其实没换"。
    [Fact]
    public void ConditionalMeasureRowsAppearOnlyWhenEnabled()
    {
        var parameters = BardPolicyParameters.Default;
        var baselineText = ScheduleFingerprint.CanonicalText(SchedulePlan.Default, parameters);
        Assert.DoesNotContain("window-tail-dot ", baselineText, StringComparison.Ordinal);
        Assert.DoesNotContain("pp-hold ", baselineText, StringComparison.Ordinal);
        Assert.Contains("song-cut-retry 1000\n", baselineText, StringComparison.Ordinal);
        Assert.Equal(13, baselineText.Split('\n', StringSplitOptions.RemoveEmptyEntries).Length);

        // 默认值下的整串指纹逐字节钉住：两个条件行不出现时，出厂排班的 hash 不许悄悄变。
        // 2026-11-22 P2b.1 换过一次：`song 116 11000` → `song 116 9500`（歌轴余量 1 500 落在军神段），
        // 旧值 9550a785…（未加余量）与 113356c3…（余量 2 500 的中间态）；
        // `song-cut-retry` 那次是无条件行，基线随它一起换过。
        // 2026-11-22 P5.2 再换一次：窗头 0/0/1/1 → 0/1/1/3（三集配对采纳的搜索冠军），
        // 旧值 ca8ed7e4…；装配 hash 同时从 944f8f3f… 变成 0437e50f…（与冠军快照逐字节相同）。
        Assert.Equal(
            "f784f2af5ffef8a2e87ec5a501873617878c905786c95c88bc75d334ea4a5ca0",
            ScheduleFingerprint.ProductionDefault);

        var tail = SchedulePlan.Default with { WindowTailDot = new WindowTailDotStep(3_560, 1_500, 12_000) };
        var tailText = ScheduleFingerprint.CanonicalText(tail, parameters);
        Assert.Contains("window-tail-dot 3560 1500 12000\n", tailText, StringComparison.Ordinal);
        Assert.NotEqual(
            ScheduleFingerprint.Of(SchedulePlan.Default, parameters),
            ScheduleFingerprint.Of(tail, parameters));

        var pp = parameters with { PpMinStacksToHold = 3, PpProcGuardMs = 1_200 };
        Assert.Contains(
            "pp-hold 3 1200\n",
            ScheduleFingerprint.CanonicalText(SchedulePlan.Default, pp),
            StringComparison.Ordinal);
        Assert.NotEqual(
            ScheduleFingerprint.Of(SchedulePlan.Default, parameters),
            ScheduleFingerprint.Of(SchedulePlan.Default, pp));

        // 只开 gate、guard 留 0 也是另一串：形状范围里 0 是合法值，不能与"没开"混同。
        var noGuard = parameters with { PpMinStacksToHold = 3 };
        Assert.Contains(
            "pp-hold 3 0\n",
            ScheduleFingerprint.CanonicalText(SchedulePlan.Default, noGuard),
            StringComparison.Ordinal);
    }
}
