using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 内核的自身增伤表（<see cref="BardDamageModifiers"/>）必须与世界侧
/// `SimulatedActionSpecs.BardDamageModifiers` 逐条一致。
///
/// <para>
/// 这两份表分居两个世界，各自的注释都写得很清楚，却没有任何机制保证它们一致——
/// 改动一边、另一边照旧，读数上完全看不出来（fidelity 走脚本回放，不经过 MPC）。
/// 这条测试把"一致"变成可执行的判据。
/// </para>
/// <para>
/// <b>它与 <see cref="BardRewardTests.TransitionRewardPricesTheDeclaredDamageModifiers"/> 是成对的</b>：
/// 这条验"表对不对"，那条验"有没有人用"。只写这一条时，把 `ProductAt` 从奖励路径里摘掉
/// 做变异验证，这里照样全绿——那正是 §32 与 §33 记过两次的同一种陷阱。
/// </para>
/// </summary>
public sealed class BardDamageModifierParityTests
{
    /// <summary>世界侧声明的每一条自身增伤，内核都要给出同一个倍率。</summary>
    [Fact]
    public void TheKernelDeclaresTheSameMultipliersAsTheWorld()
    {
        // 药水那一行单独处理：它是道具不是动作，`facts.json` 里没有 49，
        // 规划状态永远读不到它，所以内核侧只留常量、不参与乘法（见 `BardDamageModifiers.Potion` 的备注）。
        var itemStatuses = new HashSet<uint> { BardDamageModifiers.Potion };

        var compared = 0;
        foreach (var modifier in SimulatedActionSpecs.BardDamageModifiers)
        {
            if (modifier.StatusId == 0)
                continue;
            if (itemStatuses.Contains(modifier.StatusId))
                continue;

            // 世界侧：倍率 + 每层加成；层数 = 尾声中种类数。规划状态里同样的状态由 25785 施加，
            // 层数直接写在 `PlanStatusSlot.Stacks` 上。
            var worldAtOneStack = modifier.Multiplier + (modifier.PerStackBonus * 1f);
            var kernelAtOneStack = BardDamageModifiers.MultiplierOf(modifier.StatusId, stacks: 1);
            Assert.Equal(worldAtOneStack, kernelAtOneStack, 6);

            if (modifier.PerStackBonus > 0f)
            {
                var worldAtThreeStacks = modifier.Multiplier + (modifier.PerStackBonus * 3f);
                var kernelAtThreeStacks = BardDamageModifiers.MultiplierOf(modifier.StatusId, stacks: 3);
                Assert.Equal(worldAtThreeStacks, kernelAtThreeStacks, 6);
            }

            compared++;
        }

        // 三条（125 / 2964 / 2217）。少一条说明世界侧的表变了而这里没跟上。
        Assert.Equal(3, compared);
    }

    /// <summary>不在表里的状态不乘：返回 1 是读数（没加成），不是"读不到"。</summary>
    [Fact]
    public void StatusesOutsideTheTableDoNotMultiplyAnything()
    {
        foreach (var statusId in new uint[] { 128u, 141u, 1_200u, 1_201u, 2_216u, 2_218u, 3_861u, 3_863u })
            Assert.Equal(1f, BardDamageModifiers.MultiplierOf(statusId, stacks: 3));
    }

    /// <summary>多条同时挂着时相乘；已过期的那些不参与。</summary>
    [Fact]
    public void TheProductCoversEveryLiveSelfStatusAndSkipsExpiredOnes()
    {
        var state = StateWithSelfStatuses(
            (BardDamageModifiers.RagingStrikes, 1, 20_000),
            (BardDamageModifiers.RadiantFinale, 3, 20_000));

        // 猛者 1.15 × (1 + 2%×3) = 1.15 × 1.06
        Assert.Equal(1.15f * 1.06f, BardDamageModifiers.ProductAt(in state, 10_000), 5);

        // 20 000 之后两者都过期：世界侧 `AdvanceStatuses` 到点即清，内核同一口径。
        Assert.Equal(1f, BardDamageModifiers.ProductAt(in state, 20_000), 5);
    }

    /// <summary>只有层数为 0 的状态挂着时按 1 层算——照世界侧 `Stacks ?? 1` 的口径。</summary>
    [Fact]
    public void AStatusWithoutReadableStacksStillGivesItsFirstStackBonus()
    {
        Assert.Equal(1.02f, BardDamageModifiers.MultiplierOf(BardDamageModifiers.RadiantFinale, stacks: 0), 6);
    }

    private static PlannerState StateWithSelfStatuses(params (uint StatusId, byte Stacks, long ExpiresAtMs)[] statuses)
    {
        var state = default(PlannerState);
        state.NowMs = 0;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;

        for (var index = 0; index < statuses.Length; index++)
        {
            var (statusId, stacks, expiresAtMs) = statuses[index];
            var slot = new PlanStatusSlot
            {
                StatusId = statusId,
                Stacks = stacks,
                SourceObjectId = 0,
                Stamp = PlanFactStamp.Applied
            };
            slot.RefreshUntil(expiresAtMs, stacks, PlanFactStamp.Applied);
            state.SelfStatuses[index] = slot;
        }

        state.SelfStatusCount = statuses.Length;
        return state;
    }
}
