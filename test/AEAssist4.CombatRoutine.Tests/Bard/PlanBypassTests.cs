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
/// **没有任何一条自动提交路径能绕过复检**（P2-WP6）。
///
/// <para>
/// 这一组钉的是"旁路关闭"。P2 之前，玩家手动控制只在**请求 plan 之前**被问一遍
/// （<see cref="BardAiRotationEntry.OpenerAllowedBy"/>），于是起手跑到第 3 步时关掉爆发，
/// 第 4 步照样按出去——一次请求通过之后，整段序列的每一步都不再问任何问题。
/// 而药水步骤更彻底：它在 `BardAction` 决策空间之外（`CanonicalId = 0`，由宿主解析），
/// 历史上是唯一一条**完全不复检**的步骤。
/// </para>
/// <para>
/// <b>判据一律走公开面</b>：`PlanSequence` / `SequenceStep` 是 `internal`
/// （BardAI 没有对本工程开放内部访问），所以这里从
/// <see cref="PlanDefinition.Callback"/> 这个**真实执行入口**验，
/// 而不是直接调那个 internal 方法。这样测的正好是生产会走的那条路。
/// </para>
/// </summary>
public sealed class PlanBypassTests
{
    /// <summary>
    /// **起手每一步都被复检：中途禁用之后，后续步骤必须被挡。**
    ///
    /// <para>
    /// 判据：同一个控制对象、同一个 plan。先在"没禁用"时推进第 1 步（必须给出意图），
    /// 再禁用第 2 步那个动作，然后推进第 2 步——它必须被挡。
    /// </para>
    /// <para>
    /// 这条与"请求前问一遍"的区别正是可观测点：请求前的判据只回答一次、问的是**整段序列**；
    /// 若实现只在请求时问，第 2 步仍会返回 `Execute`。
    /// </para>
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

        // **中途禁用第 2 步那个动作。**
        var secondKey = plan.Steps[1].Key;
        var actionName = secondKey[(secondKey.IndexOf('.') + 1)..];
        Assert.NotEqual("potion", actionName);
        control.ApplySettings(burstDisabled: false, dotDisabled: false, BardControl.ParseBannedActions([actionName]));

        // 第 2 步：已被禁用 ⇒ 必须被挡。
        // 只在请求时复检的实现会在这里返回 Execute。
        PlanStepResult second = default;
        Assert.True(harness.Publish(frame => second = callback(frame, Context(secondKey))));
        Assert.Equal(PlanStepOutcome.Abort, second.Outcome);
        Assert.Equal(PlanAbortReason.LiveValidation, second.AbortReason);
    }

    /// <summary>
    /// **没有禁用时守卫一律放行**——反例护栏。
    ///
    /// <para>
    /// 加复检这件事如果顺手改变了"什么都没禁"的语义，整段起手会被挡在第一步，
    /// 而那在读数上表现为"起手不打了"，很难归因到复检上。
    /// </para>
    /// <para>
    /// 判据直接落在**守卫**上而不是完整执行：起手步骤能不能真的打出去还取决于
    /// 目标、射程、可用性等一堆 frame 事实，而那些与"复检"无关。
    /// 这里只问"这一格此刻被允许吗"，问得到的答案必须是"允许"。
    /// 而"允许"这件事必须有反面配对——同一条测试里禁掉一个动作之后答案必须变"不许"。
    /// </para>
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

    // 用包里自己的解析器，不另写一份表：`BardActions.TryParseKey` 是 internal，
    // 而 `BardControl.ParseBannedActions` 是公开的，所以从它反查。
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
    /// **药水步骤走的是守卫，不是绕过它**——而这一格今天**无法从行为上区分**。
    ///
    /// <para>
    /// 药水在 `BardAction` 决策空间之外，本层没有关于它的判据，所以生产守卫对药水返回 `true`。
    /// 于是"守卫排在药水短路之前"与"排在之后"**行为完全相同**——
    /// 我把这个变异做了一遍，5 条测试全绿。
    /// </para>
    /// <para>
    /// <b>如实登记：这一格是"结构正确但今天不可观测"</b>，不是"已验"。它唯一的保证是
    /// `PlanSequence` 里守卫写在药水短路之前，将来给药水加判据时不需要挪结构。
    /// 假装它被验过，比不写这条测试更糟。
    /// </para>
    /// <para>
    /// 能验的部分仍然验：药水在没禁用时给出意图、禁用一个别的动作不影响它
    /// （证明它不是因为"整段序列被挡"才通过的）。
    /// </para>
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

        // ② 禁用一个**别的**动作 ⇒ 药水仍照常（它的判据与本包的动作表无关）。
        control.ApplySettings(burstDisabled: false, dotDisabled: false, BardControl.ParseBannedActions(["stormbite"]));
        PlanStepResult stillAllowed = default;
        Assert.True(harness.Publish(frame => stillAllowed = potionCallback(frame, Context(potionKey))));
        Assert.Equal(PlanStepOutcome.Execute, stillAllowed.Outcome);
    }
    /// <summary>
    /// **没有"自动激活"的起手**：`Countdown` / `CombatStart` 那一类不能存在。
    ///
    /// <para>
    /// 自动激活是"玩家没按任何键就自己开始跑"的路径。若它存在且不带守卫，
    /// "玩家关掉爆发"在倒计时窗口里完全无效。
    /// </para>
    /// <para>
    /// 这条是**否定式判据**：内置起手全部必须是 `Explicit`。将来若有人声明了自动激活的起手，
    /// 这里会红，逼他同时回答"它的每一步复检靠什么"。
    /// </para>
    /// </summary>
    [Fact]
    public void HostActivatedOpenerCannotBypassTheRecheck()
    {
        var control = new BardControl();
        var plans = BardAiRotationEntry.CreateOpenerPlans(control);

        Assert.NotEmpty(plans);
        foreach (var plan in plans)
            Assert.Equal(PlanActivationPolicy.Explicit, plan.ActivationPolicy);

        // 而每个 plan 的回调都存在（守卫就挂在它里面）。
        Assert.All(plans, plan => Assert.NotNull(plan.Callback));
    }

    /// <summary>
    /// **无参重载不改变任何东西**：它仍然能构建出全部起手。
    ///
    /// <para>
    /// 反例护栏：加 `control` 重载时如果顺手改了无参版本的语义，
    /// 所有列 plan 清单的地方都会受影响。
    /// </para>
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

    // 用契约里那个真实的 `PlanContext`，不手写替身：手写会让"这个接口明天加了成员"
    // 变成测试里的一处编译错误，而不是生产代码里的一处遗漏。
    private static IPlanContext Context(string stepKey) =>
        new PlanContext(
            epoch: 0,
            invocation: default,
            activationId: default,
            stepKey: stepKey,
            previousOutcome: PlanPreviousOutcome.None,
            retryCount: 0);
}

