using AEAssist4.Framework.MemApi;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// RecastAdvanceDetector：从复唱组读数快照的前后差异里判断"刚用的是哪个动作"。
// 2026-10-17 真机故障的根因就在这条判据上：原实现只认 `RecastDetail.ActionId` 变了，
// 于是**同一个动作连续两发**（ActionId 不变）永远认不出来 → 不产事件 → attempt 挂满 3000ms 超时。
public sealed class RecastAdvanceDetectorTests
{
    // 一组常用组号：GCD 组与两个 oGCD 组。
    private const int GcdGroup = 58;
    private const int OgcdGroupA = 10;
    private const int OgcdGroupB = 11;
    private const int SnapshotLength = 80;

    [Fact]
    public void AChangedActionIdIsDetected()
    {
        var previous = Snapshot((GcdGroup, 7_407u, 0f));
        var current = Snapshot((GcdGroup, 16_495u, 0f));
        Assert.Equal(GcdGroup, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 回归网：原实现漏掉的那一格。同一动作连续两发时 ActionId 一字不变，只有资源条被拉回去。
    [Fact]
    public void TheSameGcdUsedTwiceInARowIsStillDetected()
    {
        var previous = Snapshot((GcdGroup, 16_495u, 2.41f));
        var current = Snapshot((GcdGroup, 16_495u, 0f));
        Assert.Equal(GcdGroup, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 充能技：用掉一层不是清零，而是把资源条扣掉"单次复唱"那么多（45s 条用掉一层 → 30s）。
    [Fact]
    public void AChargeSpentOnTheSameActionIsDetected()
    {
        var previous = Snapshot((OgcdGroupA, 36_975u, 45f));
        var current = Snapshot((OgcdGroupA, 36_975u, 30f));
        Assert.Equal(OgcdGroupA, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // GCD 组优先：同一次观测里 GCD 与 oGCD 都动了（相隔一帧的两发），先认 GCD。
    [Fact]
    public void TheGcdGroupWinsWhenSeveralGroupsMoved()
    {
        var previous = Snapshot((GcdGroup, 7_409u, 1f), (OgcdGroupB, 3_558u, 12f));
        var current = Snapshot((GcdGroup, 7_409u, 0f), (OgcdGroupB, 3_558u, 0f));
        Assert.Equal(GcdGroup, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 同一个动作连续两发且发生在 oGCD 组上：认得出，且认到的是那个组。
    // GCD 组这里在**正常推进**（Elapsed 从 0.4 长到 1.2），不许被当成回退。
    [Fact]
    public void TheSameOgcdUsedTwiceInARowIsDetected()
    {
        var previous = Snapshot((GcdGroup, 16_495u, 0.4f), (OgcdGroupB, 3_558u, 15f));
        var current = Snapshot((GcdGroup, 16_495u, 1.2f), (OgcdGroupB, 3_558u, 0f));
        Assert.Equal(OgcdGroupB, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 两级证据的先后：GCD 组有一级（换了动作）、另一个组只有二级（资源条回退）时，GCD 组照样赢。
    [Fact]
    public void TheGcdGroupWinsOverAnElapsedOnlyCandidate()
    {
        var previous = Snapshot((GcdGroup, 7_409u, 2f), (OgcdGroupB, 3_558u, 15f));
        var current = Snapshot((GcdGroup, 16_495u, 0f), (OgcdGroupB, 3_558u, 0f));
        Assert.Equal(GcdGroup, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 组闲置时资源条只增不减：不许把"什么都没发生"读成"刚用了一个动作"。
    [Fact]
    public void AnIdleGroupReportsNothing()
    {
        var previous = Snapshot((GcdGroup, 16_495u, 1.0f));
        var current = Snapshot((GcdGroup, 16_495u, 1.4f));
        Assert.Equal(RecastAdvanceDetector.NotFound, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 读不到的组报 0：宁可少报也不许猜一个动作出来（错报会把别人的 attempt 结掉）。
    [Fact]
    public void AnUnreadableGroupReportsNothing()
    {
        var previous = Snapshot((GcdGroup, 0u, 0f), (OgcdGroupA, 36_975u, 8f));
        var current = Snapshot((GcdGroup, 0u, 0f), (OgcdGroupA, 36_975u, 0f));
        Assert.Equal(OgcdGroupA, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));

        var bothUnreadable = Snapshot((GcdGroup, 0u, 0f), (OgcdGroupA, 0u, 0f));
        Assert.Equal(RecastAdvanceDetector.NotFound, RecastAdvanceDetector.Resolve(bothUnreadable, bothUnreadable, GcdGroup));
    }

    // 浮点噪声（同一帧重读的尾数抖动）不许被当成"资源条被拉回去"。
    [Fact]
    public void FloatingPointNoiseIsNotARetrigger()
    {
        var previous = Snapshot((GcdGroup, 16_495u, 1.000_4f));
        var current = Snapshot((GcdGroup, 16_495u, 1.000_0f));
        Assert.Equal(RecastAdvanceDetector.NotFound, RecastAdvanceDetector.Resolve(previous, current, GcdGroup));
    }

    // 快照长度不齐（快照换 generation、组号越界）必须不抛，并且**不许报出一个越界的组**。
    // 两级证据都要求"两边都在范围内"，所以越界的组给不出证据。
    [Fact]
    public void MismatchedSnapshotLengthsDoNotThrow()
    {
        var shortSnapshot = new RecastGroupSnapshot[1];
        shortSnapshot[0] = new(16_495u, 0f);
        var full = Snapshot((GcdGroup, 16_495u, 2.41f));

        // GCD 组只存在于长快照里：短快照这一侧读不到它，于是不给证据（不承认 GCD 组动过）。
        var fromShortCurrent = RecastAdvanceDetector.Resolve(full, shortSnapshot, GcdGroup);
        Assert.NotEqual(GcdGroup, fromShortCurrent);
        Assert.True(fromShortCurrent == RecastAdvanceDetector.NotFound || fromShortCurrent == 0);
        Assert.Equal(RecastAdvanceDetector.NotFound, RecastAdvanceDetector.Resolve(shortSnapshot, full, GcdGroup));

        // 组号本身就是非法值（负数）：一律认不出，且不抛。
        Assert.Equal(RecastAdvanceDetector.NotFound, RecastAdvanceDetector.Resolve(full, full, -1));
    }

    // 造一份定长快照，只有点名的组被填上有意义的读数。
    private static RecastGroupSnapshot[] Snapshot(params (int Group, uint ActionId, float Elapsed)[] groups)
    {
        var snapshot = new RecastGroupSnapshot[SnapshotLength];
        foreach (var (group, actionId, elapsed) in groups)
            snapshot[group] = new(actionId, elapsed);
        return snapshot;
    }

    // ── 基线：每一帧都必须换 ─────────────────────────────────────────────
    //
    // 2026-10-17 真机上剩下的那一类超时（3 次 `burst-shot`）根因不在判据本身，而在"什么时候换基线"。
    // 真机证据：① 认得出的那些提交在 +10~15ms 就被确认，说明序号推进与复唱组变化落在同一帧；
    // ② 那 3 次认不出也发生在自己提交之后 +10ms，且都是**同一动作连发、中间没有别的动作**；
    // ③ 中间夹了一发 oGCD 的同类配对全都认得出（夹在中间那发会把基线换到"这一圈已经攒了大半"那一侧）。
    // ① 排除了"序号推进时复唱组还没更新"（按那种解释认得出的那些不可能 +10ms 就被确认），
    // 于是只剩一个解释：基线停在上一发刚把资源条归零那一侧，两边的 Elapsed 都还在"刚归零"的毫秒级
    // ——本机日志不记这两个读数，所以下面那两个数是量级示意，不是实测值。
    [Fact]
    public void TheBaselineFollowsEveryFrameNotOnlyTheFramesThatAdvanceTheSequence()
    {
        var baseline = new RecastGroupBaseline();

        // 播种帧：上一发 GCD 已经打了一会儿（这是"上一帧的读数"）。
        Assert.Equal(RecastAdvanceDetector.NotFound, baseline.Observe(Snapshot((GcdGroup, 16_495u, 2.400f)), sequenceAdvanced: false, GcdGroup));
        // 第一发落地：换了资源条读数，认得出。
        Assert.Equal(GcdGroup, baseline.Observe(Snapshot((GcdGroup, 16_495u, 0.008f)), sequenceAdvanced: true, GcdGroup));

        // 中间这一圈的每一帧序号都没推进——但它们必须把基线往前带。
        Assert.Equal(RecastAdvanceDetector.NotFound, baseline.Observe(Snapshot((GcdGroup, 16_495u, 1.200f)), sequenceAdvanced: false, GcdGroup));
        Assert.Equal(RecastAdvanceDetector.NotFound, baseline.Observe(Snapshot((GcdGroup, 16_495u, 2.400f)), sequenceAdvanced: false, GcdGroup));

        // 同一动作第二发落地：基线若停在 0.008（只在推进时换），0.016 与它相比是"没有回退" → 认不出。
        Assert.Equal(GcdGroup, baseline.Observe(Snapshot((GcdGroup, 16_495u, 0.016f)), sequenceAdvanced: true, GcdGroup));
    }

    // 序号没推进的帧永远不报动作：基线换 generation 不得把"什么都没发生"读成一次触发。
    [Fact]
    public void OnlyFramesThatAdvanceTheSequenceCanReportAnAction()
    {
        var baseline = new RecastGroupBaseline();
        Assert.Equal(RecastAdvanceDetector.NotFound, baseline.Observe(Snapshot((GcdGroup, 7_407u, 0f)), sequenceAdvanced: false, GcdGroup));
        // 就算这一帧读数变了（比如游戏自己重置了某个冷却），没推进序号也一律不报。
        Assert.Equal(RecastAdvanceDetector.NotFound, baseline.Observe(Snapshot((GcdGroup, 16_495u, 0f)), sequenceAdvanced: false, GcdGroup));
    }
}
