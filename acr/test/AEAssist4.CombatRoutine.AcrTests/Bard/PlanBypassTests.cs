using AEAssist.ACR.BardAI;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Tests;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests.Bard;

/// <summary>
/// 没有任何一条自动提交路径能绕过复检：起手每一步在提交时重新过守卫，药水步骤同样经过守卫。
/// 判据从 <see cref="PlanDefinition.Callback"/> 这个真实执行入口验（`PlanSequence` / `SequenceStep` 是 internal）。
/// </summary>
public sealed class PlanBypassTests
{
    /// <summary>
    /// 起手每一步都被复检：请求之后禁用第 2 步的动作，推进第 2 步必须被挡；
    /// 只在请求时复检的实现会在这里返回 `Execute`。
    /// </summary>
    [Fact]
    public void OpenerStepsAreRecheckedAtEachSubmissionNotJustAtRequest()
    {
        var control = new BardControl();
        var plan = FirstOpener(BardAiRotationEntry.CreateOpenerPlans(control));
        var callback = plan.Callback!;

        // 第 1 步：没禁用 ⇒ 不该被挡。
        var harness = new HeadlessCombatHarness();
        PlanStepResult first = default;
        Assert.True(harness.Publish(frame => first = callback(frame, Context(plan.Steps[0].Key))));
        Assert.NotEqual(PlanStepOutcome.Abort, first.Outcome);

        // 中途禁用第 2 步那个动作。
        var secondKey = plan.Steps[1].Key;
        var actionName = secondKey[(secondKey.IndexOf('.') + 1)..];
        Assert.NotEqual("potion", actionName);
        control.ApplySettings(burstDisabled: false, dotDisabled: false, BardControl.ParseBannedActions([actionName]));

        // 第 2 步：已被禁用 ⇒ 必须被挡。
        PlanStepResult second = default;
        Assert.True(harness.Publish(frame => second = callback(frame, Context(secondKey))));
        Assert.Equal(PlanStepOutcome.Abort, second.Outcome);
        Assert.Equal(PlanAbortReason.LiveValidation, second.AbortReason);
    }

    /// <summary>
    /// 没有禁用时守卫一律放行；同一条测试里禁掉一个动作之后，同一判据必须翻面。
    /// </summary>
    [Fact]
    public void WithoutBansTheGuardAllowsEveryStep()
    {
        var control = new BardControl();
        var plan = FirstOpener(BardAiRotationEntry.CreateOpenerPlans(control));

        // 没禁用：每个动作都不在禁用集合里。
        foreach (var step in plan.Steps)
        {
            var name = step.Key[(step.Key.IndexOf('.') + 1)..];
            if (name == "potion" || !TryParseBardAction(name, out var action))
                continue;
            Assert.False(control.IsBlocked(action), $"{name} must not be blocked before any ban is set");
        }

        // 禁掉第一个非药水动作之后，同一个判据必须翻面。
        foreach (var step in plan.Steps)
        {
            var name = step.Key[(step.Key.IndexOf('.') + 1)..];
            if (name == "potion" || !TryParseBardAction(name, out var action))
                continue;

            control.ApplySettings(burstDisabled: false, dotDisabled: false, BardControl.ParseBannedActions([name]));
            Assert.True(control.IsBlocked(action), $"{name} must be blocked after banning it");
            break;
        }
    }

    // 用包里公开的 `BardControl.ParseBannedActions` 反查动作。
    private static bool TryParseBardAction(string key, out BardAction action)
    {
        var bits = BardControl.ParseBannedActions([key]);
        action = default;
        if (bits == 0)
            return false;
        for (var index = 0; index < BardActions.Count; index++)
        {
            var candidate = (BardAction)index;
            if (BardControl.ParseBannedActions([key]) == (1UL << index))
            {
                action = candidate;
                return true;
            }
        }

        return false;
    }

    /// <summary>
    /// 药水步骤走的是守卫，不是绕过它。药水在 `BardAction` 决策空间之外，本层没有关于它的判据，
    /// 守卫对药水恒为 `true`，所以这一格结构正确但不可观测；能验的是没禁用时给出意图、
    /// 禁用一个别的动作不影响它。
    /// </summary>
    [Fact]
    public void PotionStepsGoThroughTheGuardNotAroundIt()
    {
        var control = new BardControl();
        var plans = BardAiRotationEntry.CreateOpenerPlans(control);

        var potion = FindPotionStep(plans);
        Assert.NotNull(potion);

        // ① 没禁用 ⇒ 药水给出意图。
        var harness = new HeadlessCombatHarness();
        var potionCallback = potion!.Value.Callback;
        var potionKey = potion.Value.StepKey;
        PlanStepResult allowed = default;
        Assert.True(harness.Publish(frame => allowed = potionCallback(frame, Context(potionKey))));
        Assert.Equal(PlanStepOutcome.Execute, allowed.Outcome);

        // ② 禁用一个别的动作 ⇒ 药水仍照常（它的判据与本包的动作表无关）。
        control.ApplySettings(burstDisabled: false, dotDisabled: false, BardControl.ParseBannedActions(["stormbite"]));
        PlanStepResult stillAllowed = default;
        Assert.True(harness.Publish(frame => stillAllowed = potionCallback(frame, Context(potionKey))));
        Assert.Equal(PlanStepOutcome.Execute, stillAllowed.Outcome);
    }

    /// <summary>
    /// 无参重载与带 `control` 的重载构建出同一份起手清单。
    /// </summary>
    [Fact]
    public void TheParameterlessOverloadStillBuildsEveryOpener()
    {
        var withControl = BardAiRotationEntry.CreateOpenerPlans(new BardControl());
        var without = BardAiRotationEntry.CreateOpenerPlans();

        Assert.Equal(without.Count, withControl.Count);
        for (var index = 0; index < without.Count; index++)
            Assert.Equal(without[index].Key, withControl[index].Key);
    }

    // ── 夹具 ────────────────────────────────────────────────────────────────

    private static PlanDefinition FirstOpener(IReadOnlyList<PlanDefinition> plans)
    {
        foreach (var plan in plans)
        {
            if (plan.Key.StartsWith("opener.", StringComparison.Ordinal) && plan.Steps.Count >= 2)
                return plan;
        }

        throw new InvalidOperationException("the package must ship at least one opener with two or more steps");
    }

    private static (string StepKey, PlanStepCallback Callback)? FindPotionStep(IReadOnlyList<PlanDefinition> plans)
    {
        foreach (var plan in plans)
        {
            foreach (var step in plan.Steps)
            {
                if (!step.Key.Contains("potion", StringComparison.Ordinal))
                    continue;
                return (step.Key, plan.Callback!);
            }
        }

        return null;
    }

    // 用契约里真实的 `PlanContext`：接口加成员时这里会编译失败，而不是留下手写替身。
    private static IPlanContext Context(string stepKey) =>
        new PlanContext(
            epoch: 0,
            invocation: default,
            activationId: default,
            stepKey: stepKey,
            previousOutcome: PlanPreviousOutcome.None,
            retryCount: 0);
}
