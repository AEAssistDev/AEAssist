using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 分段威力两侧对账：内核的 <see cref="BardPotencyScalings"/> 必须与世界侧
/// <c>SimulatedActionSpecs.BardPotencyScalings</c> / <c>BardLinearPotencyScalings</c> 说同一件事。
///
/// <para>
/// 为什么需要这条：与 <see cref="BardHitScalings"/> 一样，档位是**内核侧手写的第二份声明**
/// （事实表今天不导分段）。两份声明就会漂，而漂了不会抛——只会让搜索把整类动作定价错：
/// 绝峰箭满资源时被低估 5 倍、"攒着不用"于是成了最优；完美音调两头都错、相对顺序还可能翻过来。
/// 所以把"漂了"变成一次断言。
/// </para>
/// <para>
/// 世界侧取档的口径是"**从高到低声明、取第一档成立**"（见 `SimulatedActionSpecs` 的注释：
/// 顺序写反会永远命中低档）。内核必须逐档复现同一个结果，而不是只复现"有档位"这件事。
/// </para>
/// </summary>
public sealed class BardPotencyScalingParityTests
{
    /// <summary>
    /// **有线性的先看线性**：绝峰箭是"每一点灵魂之声都涨"的形式，世界侧单列一张表。
    /// </summary>
    /// <remarks>
    /// 世界侧今天只有一条：`new(16496, SoulVoice, FieldBase: 20, PotencyAtBase: 140, PotencyPerPoint: 7)`。
    /// 判据按**世界侧的参数**算期望值，而不是在内核里复述 140 + 7 × (v − 20) ——
    /// 复述的话两边一起漂时断言照样通过。
    /// </remarks>
    [Fact]
    public void TheKernelReproducesTheWorldLinearScaling()
    {
        var world = SimulatedActionSpecs.BardLinearPotencyScalings;
        Assert.NotEmpty(world);

        foreach (var scaling in world)
        {
            var spec = FindSpec(scaling.ActionId);

            // 覆盖三档：基准点、基准点以下（退回基础档）、满值。
            foreach (var fieldValue in new[] { scaling.FieldBase, scaling.FieldBase + 30, 100 })
            {
                var state = StateWith(scaling.Field, fieldValue);
                var expected = scaling.PotencyAtBase
                               + (scaling.PotencyPerPoint * (fieldValue - scaling.FieldBase));
                Assert.Equal(
                    expected,
                    BardPotencyScalings.PotencyOf(in state, (int)scaling.ActionId, spec.Potency));
            }

            // 低于基准点：世界侧读不到（`fieldValue >= FieldBase` 不成立）⇒ 退回规格里的固定威力。
            // 这一条是**边界**，不是重复：内核的第一版会在 soulVoice < 20 时也套线性公式，
            // 于是 0 点灵魂之声的绝峰箭算出 140 − 7×20 = 0 威力，比基础档还低。
            var belowBase = StateWith(scaling.Field, scaling.FieldBase - 1);
            Assert.Equal(
                spec.Potency,
                BardPotencyScalings.PotencyOf(in belowBase, (int)scaling.ActionId, spec.Potency));
        }
    }

    /// <summary>
    /// **档位逐条比对**：世界侧声明几档，内核在同一个状态下就必须给出同一个威力。
    /// </summary>
    /// <remarks>
    /// 断言写成"逐条比对"而不是"数一数有几档"：少一档与多一档都可能让循环跑不到，
    /// 而漏掉一个动作 id 恰恰是这个缺陷的形状（第一版就漏了影噬箭与百首龙牙箭）。
    /// </remarks>
    [Fact]
    public void TheKernelDeclaresTheSamePotencyTiersAsTheWorld()
    {
        var world = SimulatedActionSpecs.BardPotencyScalings;
        Assert.NotEmpty(world);

        foreach (var scaling in world)
        {
            var spec = FindSpec(scaling.ActionId);

            for (var tierIndex = 0; tierIndex < scaling.Tiers.Count; tierIndex++)
            {
                var tier = scaling.Tiers[tierIndex];

                // 满足第 i 档的前提时，世界侧取的是**第一个成立**的档——而档是从高到低声明的，
                // 所以满足高档必然同时满足低档，第一个成立的就是第 i 档本身。
                var state = StateMeeting(tier.Condition);
                Assert.Equal(
                    tier.Potency,
                    BardPotencyScalings.PotencyOf(in state, (int)scaling.ActionId, spec.Potency));
            }

            // "都不成立"只有一种情形：连**最低**那一档的前提都不到。那时世界侧退回基础档。
            // 注意不能对每一档都断言"前提不成立 ⇒ 基础档"：第 2 档不成立而第 3 档成立时，
            // 世界侧给出的是第 3 档的威力，不是我这一档的 base——第一版就是这么写错的。
            var lowest = scaling.Tiers[^1];
            var without = StateNotMeeting(lowest.Condition);
            Assert.Equal(
                spec.Potency,
                BardPotencyScalings.PotencyOf(in without, (int)scaling.ActionId, spec.Potency));
        }
    }

    /// <summary>
    /// 没有档位声明的动作一律等于基础档。
    /// </summary>
    /// <remarks>
    /// 这一条挡的是"把档位写成 `actionId == 7404 || actionId >= 16494` 之类的族判据"：
    /// 那样影噬箭在**任何**状态下都会变 300，而不是只在纷乱箭下。判据取一批明显不该有档位的
    /// 动作（重矢箭 / 辉煌箭 / 伶牙俐齿 / 侧风诱导箭），在一个"什么都拉满"的状态里验。
    /// </remarks>
    [Fact]
    public void ActionsWithoutADeclaredTierStayAtTheBasePotency()
    {
        var state = StateWithEverythingMaxed();

        foreach (var actionId in new uint[] { 3_558, 7_409, 3_560, 16_495, 100 })
        {
            var spec = FindSpec(actionId);
            Assert.Equal(spec.Potency, BardPotencyScalings.PotencyOf(in state, (int)actionId, spec.Potency));
        }
    }

    private static BardActionSpec FindSpec(uint actionId)
    {
        var spec = BardActionTable.Find((int)actionId);
        Assert.NotNull(spec);
        return spec!;
    }

    private static PlannerState StateMeeting(in SimulatedSkillCondition condition)
    {
        var state = BaseState();

        switch (condition.Kind)
        {
            case SimulatedConditionKind.OwnsStatus:
                AddSelfStatus(ref state, condition.StatusId, stacks: 1);
                break;

            case SimulatedConditionKind.OwnsStatusWithStacks:
                AddSelfStatus(ref state, condition.StatusId, condition.Value);
                break;

            case SimulatedConditionKind.GaugeAtLeast:
                state.SetGauge(GaugeOf(condition.Field), condition.Value, PlannerClock.UnknownMs, PlanFactStamp.Observed);
                break;

            default:
                Assert.Fail($"the parity test does not know how to satisfy {condition.Kind}");
                break;
        }

        return state;
    }

    private static PlannerState StateNotMeeting(in SimulatedSkillCondition condition)
    {
        var state = BaseState();

        switch (condition.Kind)
        {
            // 状态类前提"不成立"就是不挂它——基础状态里没有任何自身状态。
            case SimulatedConditionKind.OwnsStatus:
            case SimulatedConditionKind.OwnsStatusWithStacks:
                break;

            // 量谱类前提"不成立"是**低于**门槛一格，不是"字段不存在"：
            // 后者与"值为 0"在 `GaugeOf` 里已经不可区分，用 0 会让这条断言在门槛为 1 时退化。
            case SimulatedConditionKind.GaugeAtLeast:
                var below = condition.Value - 1;
                if (below > 0)
                {
                    state.SetGauge(GaugeOf(condition.Field), below, PlannerClock.UnknownMs, PlanFactStamp.Observed);
                }
                break;

            default:
                Assert.Fail($"the parity test does not know how to violate {condition.Kind}");
                break;
        }

        return state;
    }

    private static PlannerState BaseState()
    {
        var state = default(PlannerState);
        state.NowMs = 1_000;
        state.GcdDurationMs = 2_500;
        state.Hp = 100_000;
        state.MaxHp = 100_000;
        state.CombatEndMs = 120_000;
        return state;
    }

    private static PlannerState StateWith(SimulatedGaugeField field, int value)
    {
        var state = BaseState();
        state.SetGauge(GaugeOf(field), value, PlannerClock.UnknownMs, PlanFactStamp.Observed);
        return state;
    }

    private static PlannerState StateWithEverythingMaxed()
    {
        var state = BaseState();
        state.SetGauge(PlanGaugeField.Repertoire, 3, PlannerClock.UnknownMs, PlanFactStamp.Observed);
        state.SetGauge(PlanGaugeField.SoulVoice, 100, PlannerClock.UnknownMs, PlanFactStamp.Observed);
        AddSelfStatus(ref state, BardPotencyScalings.BarrageStatus, stacks: 1);
        AddSelfStatus(ref state, BardPotencyScalings.RadiantEncoreReadyStatus, stacks: 3);
        return state;
    }

    private static void AddSelfStatus(ref PlannerState state, uint statusId, int stacks)
    {
        var index = state.SelfStatusCount;
        var slot = new PlanStatusSlot
        {
            StatusId = statusId,
            Stacks = (byte)Math.Clamp(stacks, 1, byte.MaxValue),
            SourceObjectId = 0,
            Stamp = PlanFactStamp.Applied
        };
        slot.RefreshUntil(60_000, slot.Stacks, PlanFactStamp.Applied);
        state.SelfStatuses[index] = slot;
        state.SelfStatusCount += 1;
    }

    /// <summary>世界侧的量谱字段到内核字段的映射；两个枚举必须一一对应。</summary>
    private static PlanGaugeField GaugeOf(SimulatedGaugeField field)
    {
        if (field == SimulatedGaugeField.Repertoire)
            return PlanGaugeField.Repertoire;
        if (field == SimulatedGaugeField.SoulVoice)
            return PlanGaugeField.SoulVoice;
        throw new Xunit.Sdk.XunitException($"the parity test does not map {field}");
    }
}
