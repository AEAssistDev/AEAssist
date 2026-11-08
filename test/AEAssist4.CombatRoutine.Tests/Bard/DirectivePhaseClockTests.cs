using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Bard;
using AEAssist.ACR.BardAI.Decision;
using AEAssist4.CombatRoutine.Ai.Planning;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

/// <summary>
/// 相位特征必须读"开怪后经过时间"（<see cref="PlannerState.PhaseNowMs"/>），而不是帧采样时刻。
///
/// <para>
/// 训练时相位从 0 起算、队伍支援窗固定落在 `[5 000, 25 000)`；真机帧时刻是游戏进程单调时钟，
/// 不分开的话窗判定落在任意位置——实测真机 199 秒 `battle-voice` / `radiant-finale` 一发没有，
/// 同策略在模拟器里 2/2。
/// </para>
/// </summary>
public class DirectivePhaseClockTests
{
    private const int PartyActiveFeature = 10;

    [Fact]
    public void PartyWindowReadsTheFightClock()
    {
        Span<float> features = stackalloc float[DirectiveFeatures.Length];

        // 帧时刻很大（模拟真机开服几小时）、相位在窗内：必须判成开窗。
        var inside = State(nowMs: 5_000_000, phaseNowMs: 10_000);
        DirectiveFeatures.BuildState(in inside, features);
        Assert.Equal(1f, features[PartyActiveFeature]);

        // 同样的帧时刻、相位在窗外：必须判成没开窗（不能因为帧时刻恰好落进窗口就误判）。
        var outside = State(nowMs: 5_000_000, phaseNowMs: 40_000);
        DirectiveFeatures.BuildState(in outside, features);
        Assert.Equal(0f, features[PartyActiveFeature]);
    }

    [Fact]
    public void UnprojectedStateFallsBackToTheFrameClock()
    {
        Span<float> features = stackalloc float[DirectiveFeatures.Length];

        // 规划器/测试里没有相位投影时行为与原实现一致：按帧时刻算，10 秒在窗内。
        var legacy = State(nowMs: 10_000, phaseNowMs: 0);
        DirectiveFeatures.BuildState(in legacy, features);
        Assert.Equal(1f, features[PartyActiveFeature]);

        // 而这正是真机的旧病：帧时刻 5 000 000（% 120 000 = 80 000）落在窗外，团辅位永远不亮。
        var realGame = State(nowMs: 5_000_000, phaseNowMs: 0);
        DirectiveFeatures.BuildState(in realGame, features);
        Assert.Equal(0f, features[PartyActiveFeature]);
    }

    /// <summary>
    /// 生产权重（嵌入资源那份）在真机时钟上仍必须点亮团辅位。
    ///
    /// <para>
    /// 上面两条只钉"特征怎么算"；这一条钉"算出来的特征送进真权重后，团辅位还够不够得着"。
    /// 判据取两侧：战斗第 10 秒时位必须亮；退回帧时刻时**开窗那一格必须灭**——那正是真机旧病的
    /// 形状（窗判定跟着帧时钟漂），而"位本身还亮不亮"随每次重训的权重走，钉不住也不该钉。
    /// </para>
    /// <para>
    /// 早期版本这里钉的是"退回帧时钟后位必须灭"。换了两次模型之后同一状态在别的格里已经够得着
    /// 阈值，于是它变成了一条**模型指纹**测试：重训就得改，改了也说明不了什么。现在钉特征。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProductionPolicyStillFiresThePartyBitOnARealGameClock()
    {
        var kernel = new BardPlanningKernel(150_000);
        var net = DirectivePolicyResource.Load();

        Span<GreedyCandidate> candidates = stackalloc GreedyCandidate[GreedyCandidates.Capacity];
        Span<float> features = stackalloc float[DirectiveFeatures.Length];

        // 帧时刻落在队伍窗外（4 832 000 % 120 000 = 32 000），相位在第 10 秒的窗内。
        var state = kernel.EmptyUnknown();
        state.NowMs = 4_832_000;
        state.PhaseNowMs = 10_000;
        DirectiveFeatures.Build(kernel, in state, PlanActionKind.Gcd, BardDirective.ReleaseEverything, candidates, features);
        Assert.True(
            net.Decide(features).Has(BardDirectiveGroup.Party),
            "the party bit must stay reachable when the phase clock is the fight clock");

        // 同状态退回帧时刻（相位修复之前的行为）：队伍窗的"开窗"那一格必须灭。
        // 11/12 两格是"距开窗/关窗多远"，窗外本来就有值，不能一起钉成 0。
        state.PhaseNowMs = 0;
        DirectiveFeatures.Build(kernel, in state, PlanActionKind.Gcd, BardDirective.ReleaseEverything, candidates, features);
        Assert.Equal(0f, features[PartyActiveFeature]);
    }

    private static PlannerState State(long nowMs, long phaseNowMs)
    {
        var state = new BardPlanningKernel(150_000).EmptyUnknown();
        state.NowMs = nowMs;
        state.PhaseNowMs = phaseNowMs;
        return state;
    }
}
