using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 队伍剖面指纹：同一份 <see cref="SimulatedPartySpec"/> 必须给同一串，九个字段动一个都必须换一串。
///
/// <para>
/// 与排班指纹同一种口径：这里不钉死某个哈希值，钉的是确定性、逐字段敏感与规范文本的行名；
/// 钉死哈希会在每次正当调 profile 时要求改测试，反而掩盖"改了尺子"这件事。
/// </para>
/// </summary>
public class ProfileFingerprintTests
{
    [Fact]
    public void TheSameSpecAlwaysGivesTheSameLowercaseHex()
    {
        var first = ProfileFingerprint.Of(SimulatedPartySpec.Default);
        var second = ProfileFingerprint.Of(SimulatedPartySpec.Default);

        Assert.Equal(first, second);
        Assert.Equal(64, first.Length);
        Assert.Equal(first.ToLowerInvariant(), first);
        Assert.All(first, character => Assert.True(character is >= '0' and <= '9' or >= 'a' and <= 'f'));
        Assert.Equal(ProfileFingerprint.Default, first);
    }

    // 九个字段都是尺子的一部分：改了它而指纹不变，报告就分不清两次读数差在哪。
    [Fact]
    public void EveryProfileFieldChangesTheFingerprint()
    {
        var baseline = ProfileFingerprint.Of(SimulatedPartySpec.Default);
        var defaultSpec = SimulatedPartySpec.Default;

        var dpsRatio = defaultSpec with { DpsRatio = 3.5f };
        var referenceDps = defaultSpec with { ReferencePlayerDps = 211f };
        var cycleMs = defaultSpec with { CycleMs = 120_001 };
        var burstStartMs = defaultSpec with { BurstStartMs = 5_001 };
        var burstDurationMs = defaultSpec with { BurstDurationMs = 25_001 };
        var burstFactor = defaultSpec with { BurstFactor = 2.5f };
        var supportStartMs = defaultSpec with { SupportStartMs = 5_001 };
        var supportDurationMs = defaultSpec with { SupportDurationMs = 20_001 };
        var supportFactor = defaultSpec with { SupportFactor = 1.2f };

        Assert.NotEqual(baseline, ProfileFingerprint.Of(dpsRatio));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(referenceDps));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(cycleMs));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(burstStartMs));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(burstDurationMs));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(burstFactor));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(supportStartMs));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(supportDurationMs));
        Assert.NotEqual(baseline, ProfileFingerprint.Of(supportFactor));
    }

    // 指纹靠"每行一个字段、名字空一格"消歧：同一串原文不随区域设置变，也能看出差在哪一行。
    [Fact]
    public void TheCanonicalTextNamesEveryFieldInFixedOrder()
    {
        var text = ProfileFingerprint.CanonicalText(SimulatedPartySpec.Default);
        var lines = text.Split('\n', StringSplitOptions.RemoveEmptyEntries);

        Assert.Equal("profile-v2", lines[0]);
        Assert.Equal(
            [
                "dps-ratio 3",
                "reference-player-dps 210",
                "cycle-ms 120000",
                "burst-start-ms 5000",
                "burst-duration-ms 25000",
                "burst-factor 2",
                "support-start-ms 5000",
                "support-duration-ms 20000",
                "support-factor 1.15",
                "support-window-count 0",
            ],
            lines.Skip(1));
    }

    // 支援窗表（party-follow）也是尺子的一部分：换窗位、换顺序、换数量都必须换指纹。
    [Fact]
    public void TheSupportWindowTableChangesTheFingerprint()
    {
        var baseline = ProfileFingerprint.Of(SimulatedPartySpec.Default);
        var oneWindow = SimulatedPartySpec.Default with
        {
            SupportWindows = [new SimulatedSupportWindow(40_000, 55_000)]
        };
        var twoWindows = SimulatedPartySpec.Default with
        {
            SupportWindows =
            [
                new SimulatedSupportWindow(40_000, 55_000),
                new SimulatedSupportWindow(180_000, 195_000),
            ]
        };
        var reversed = SimulatedPartySpec.Default with
        {
            SupportWindows =
            [
                new SimulatedSupportWindow(180_000, 195_000),
                new SimulatedSupportWindow(40_000, 55_000),
            ]
        };

        Assert.NotEqual(baseline, ProfileFingerprint.Of(oneWindow));
        Assert.NotEqual(ProfileFingerprint.Of(oneWindow), ProfileFingerprint.Of(twoWindows));
        // 顺序是协议的一部分：世界按顺序比对，不做合并。
        Assert.NotEqual(ProfileFingerprint.Of(twoWindows), ProfileFingerprint.Of(reversed));

        var text = ProfileFingerprint.CanonicalText(twoWindows);
        Assert.Contains("support-window-count 2\n", text, StringComparison.Ordinal);
        Assert.Contains("support-window-start-ms 40000\nsupport-window-end-ms 55000\n", text, StringComparison.Ordinal);
    }
}
