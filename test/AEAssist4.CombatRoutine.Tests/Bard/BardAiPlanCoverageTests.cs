using System.Reflection;
using AEAssist.ACR.BardAI.Runtime;
using AEAssist.ACR.BardAI.Valuation;
using AEAssist.ACR.BardAI.Decision;
using AEAssist.ACR.BardAI.Diagnostics;
using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 起手序列与 AI catalog 的 key 集合必须对得上。2026-10-19 真机前的一次提交把起手接进 AI 包，
// 但共享数据还写着 `windbite`/`venomous-bite`（Demo 的替换源 key），AI catalog 只有 100 级规范 key
// `stormbite`/`caustic-bite`；plan 第一步 `TryFind` 失败 → `Abort(LiveValidation)`，整段起手静默消失。
// 这条测试直接核"每个 plan 步骤的动作 key 都在 catalog 里"，比跑一遍 120 秒更早、更准。
public class BardAiPlanCoverageTests
{
    [Fact]
    public void EveryOpenerStepResolvesAgainstTheAiCatalog()
    {
        var plans = BuildPlans();

        // 三套起手（2G / 3G / 4G）；1G、3G70-80、5G70、FR 已按用户 2026-11-08 的要求删除。
        //
        // 本包没有"只钉倒计时 1.5 秒的狂风蚀箭、其余交给策略"那套 plan：预拉由规划器按动作的落地延迟自己算
        // （`PlannerState.InCountdown` + `BardPlanningKernel` 的预拉门），
        // 再留一条写死 id 的 plan 就是第二套预拉逻辑，会在规划器已经决定"这一发不该拉"时
        // 照样把技能按出去。所以这条断言反过来：清单里不该再有它。
        //
        // 数字 3 就是 `BardOpeners.All` 的条数；那个类型是 internal，测试侧只能写常量。
        Assert.Equal(3, plans.Count);
        Assert.DoesNotContain(plans, plan => plan.Key == "opener.prepull");

        var catalogKeys = BardActions.Entries
            .Select(entry => entry.Key.Value)
            .ToHashSet(StringComparer.Ordinal);

        // 起手里的药水是 plan 专用条目（不在策略动作枚举里），也必须能被 plan 解析。
        Assert.Contains("potion", catalogKeys);

        foreach (var plan in plans)
        {
            Assert.NotEmpty(plan.Steps);
            foreach (var step in plan.Steps)
            {
                var actionKey = StepActionKey(step.Key);
                Assert.True(catalogKeys.Contains(actionKey),
                    $"Plan '{plan.Key}' step '{step.Key}' resolves to '{actionKey}', which is not in the AI action catalog.");
            }
        }
    }

    private static IReadOnlyList<PlanDefinition> BuildPlans()
    {
        var type = typeof(BardActions).Assembly.GetType("AEAssist.ACR.BardAI.Runtime.BardAiPlans");
        Assert.NotNull(type);
        // 显式选零参数那个重载：`Build` 现在有两个（无参与带 `control`）。
        // 只按名字取会撞 `TargetParameterCountException`，而那在读数上像"plan 构建失败"。
        var method = type.GetMethod("Build", BindingFlags.Public | BindingFlags.Static, Type.EmptyTypes);
        Assert.NotNull(method);
        var plans = method.Invoke(null, null);
        return Assert.IsAssignableFrom<IReadOnlyList<PlanDefinition>>(plans);
    }

    // 步骤键是 "01.stormbite"；取第一个点之后的动作 key。
    private static string StepActionKey(string stepKey)
    {
        var separator = stepKey.IndexOf('.');
        return separator >= 0 ? stepKey[(separator + 1)..] : stepKey;
    }
}

