using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 模型哈希的失效性：**改一个字节，哈希就得变**。
///
/// <para>
/// 这一个文件守的是缓存键的第四个分量。它坏掉的方式非常安静：哈希算错之后，
/// 模型改了、缓存没失效，程序继续跑、断言继续绿，只是偶尔给出按旧模型算出来的计划。
/// 所以这里的判据不是"哈希等于某个常数"（那只会把实现抄一遍），而是三类改动各自都必须移动哈希。
/// </para>
/// <para>
/// 全部用例都走**显式参数重载**：把模型内容当参数传进去，于是"改了内容"与"哈希变了"之间的因果
/// 是真正的因果。默认重载 <see cref="BardModelHash.Compute()"/> 与它共用同一个实现，
/// 另有一条断言钉住两者的相等关系。
/// </para>
/// </summary>
public sealed class BardModelHashTests
{
    /// <summary>现行源算出的哈希：默认重载必须与显式传现行源的结果相等。</summary>
    [Fact]
    public void DefaultOverloadEqualsTheExplicitCurrentSources()
    {
        Assert.Equal(
            BardModelHash.Compute(BardActionTable.Actions, GeneratedFacts.Gauge, PlanEventOrder.KindsInOrder),
            BardModelHash.Compute());
        Assert.Equal(BardModelHash.Compute(), BardModelHash.Current);
    }

    /// <summary>
    /// **静态表改了 → 哈希变**：只把一发 GCD 的威力从 160 改成 161，其余一字不动。
    ///
    /// <para>
    /// 这是最容易被漏掉的一类模型变化：没人改代码路径，只是数值表被更新（平衡性热修、事实表重生成）。
    /// 哈希不动的话，缓存里那些"看起来还对得上"的方案会继续按旧威力估值。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionTableChangeInvalidatesTheHash()
    {
        var baseline = BardModelHash.Compute();
        var actions = BardActionTable.Actions.ToArray();

        // 找一发真的造成伤害的 GCD（威力 0 的动作改威力也能测，但这里要挑一个语义上合理的）。
        var index = Array.FindIndex(actions, static spec => spec.IsGcd && spec.Potency > 0f);
        Assert.True(index >= 0, "the action table must contain at least one damaging GCD");
        var original = actions[index].Potency;

        actions[index] = WithPotency(actions[index], original + 1f);
        var changed = BardModelHash.Compute(actions, GeneratedFacts.Gauge, PlanEventOrder.KindsInOrder);

        Assert.NotEqual(baseline, changed);
    }

    /// <summary>
    /// **动态规则改了 → 哈希变**：Muse 速度曲线、4/5 判定节拍、贤者歌减复唱量各自都要移动哈希。
    ///
    /// <para>
    /// 这三条是 <c>MechanicsProfileHash</c> 当年完全看不见的东西：它们不是动作表的一部分，
    /// 却直接决定"下一发该打什么"。只测其中一条会漏掉另外两条的接线，所以三条都测。
    /// </para>
    /// </summary>
    [Fact]
    public void DynamicRuleChangeInvalidatesTheHash()
    {
        var baseline = BardModelHash.Compute();
        var gauge = GeneratedFacts.Gauge;

        // ① Muse 速度曲线：每层折扣从 1/2/4/12 改成 1/2/4/20。
        var fasterMuse = gauge with { MuseSpeedPercentByStack = [1, 2, 4, 20] };
        Assert.NotEqual(baseline, ComputeWith(fasterMuse));

        // ② 4/5 判定节拍：一个周期里成功的次数少一次。
        var slowerProc = gauge with { ProcSuccessesPerCycle = gauge.ProcSuccessesPerCycle - 1 };
        Assert.NotEqual(baseline, ComputeWith(slowerProc));

        // ③ 贤者歌减复唱：7 500 改成 7 400。
        var weakerBallad = gauge with { BalladRecastReductionMs = gauge.BalladRecastReductionMs - 100 };
        Assert.NotEqual(baseline, ComputeWith(weakerBallad));
    }

    /// <summary>
    /// **结算顺序改了 → 哈希变**：只交换两个种类的相对先后，其余不动。
    ///
    /// <para>
    /// 同刻事件的先后是契约的一部分：让"状态施加"与"buff 到期"换个先后，同一毫秒的推演结果就不同。
    /// 如果哈希读的是枚举声明序而不是 `PlanEventOrder` 这份表，那么"改契约里的序"这件事
    /// 在哈希里完全看不出来——这条用例正是钉住"读的是那份表"。
    /// </para>
    /// </summary>
    [Fact]
    public void SettlementOrderChangeInvalidatesTheHash()
    {
        var baseline = BardModelHash.Compute();
        var order = PlanEventOrder.KindsInOrder.ToArray();

        var applied = Array.IndexOf(order, PlanEventKind.StatusApplied);
        var expired = Array.IndexOf(order, PlanEventKind.BuffExpired);
        Assert.True(applied >= 0 && expired >= 0);
        Assert.True(applied < expired, "the contract settles StatusApplied before BuffExpired");

        (order[applied], order[expired]) = (order[expired], order[applied]);
        var swapped = BardModelHash.Compute(BardActionTable.Actions, GeneratedFacts.Gauge, order);

        Assert.NotEqual(baseline, swapped);

        // 只交换、不改内容：把序换回去必须回到同一个哈希——否则这个函数不是纯的。
        (order[applied], order[expired]) = (order[expired], order[applied]);
        Assert.Equal(baseline, BardModelHash.Compute(BardActionTable.Actions, GeneratedFacts.Gauge, order));
    }

    /// <summary>
    /// **哈希与区域设置无关**：把当前线程的区域换成"小数点用逗号"的那一档，哈希必须一字不变。
    ///
    /// <para>
    /// 这条守住的是"浮点不许走文化相关的格式化"。一旦有人把 <c>value.ToString()</c> 写进哈希，
    /// 同一份模型在德语/法语系统上就会得到不同的缓存键——那种 bug 只在别人的机器上出现。
    /// </para>
    /// <para>
    /// **必须用带小数的威力**：现行动作表里的威力恰好全是整数，<c>"160"</c> 在任何区域都长成同一个样子，
    /// 于是"拿整数表测文化无关性"是一条永远绿的空断言。这里显式造一个 <c>123.5</c>：
    /// 德语下它是 <c>"123,5"</c>，与 <c>"123.5"</c> 不同，格式化路线当场暴露。
    /// </para>
    /// </summary>
    [Fact]
    public void HashIsCultureInvariant()
    {
        var actions = BardActionTable.Actions.ToArray();
        var index = Array.FindIndex(actions, static spec => spec.IsGcd && spec.Potency > 0f);
        Assert.True(index >= 0, "the action table must contain at least one damaging GCD");

        // 带小数的威力：区域设置只在这类值上才有区别。
        const float fractional = 123.5f;
        actions[index] = WithPotency(actions[index], fractional);

        var original = System.Globalization.CultureInfo.CurrentCulture;
        var baseline = BardModelHash.Compute(actions, GeneratedFacts.Gauge, PlanEventOrder.KindsInOrder);

        try
        {
            System.Globalization.CultureInfo.CurrentCulture = new System.Globalization.CultureInfo("de-DE");

            // 先自检：这个区域确实会把那个小数格式化成逗号，否则本用例什么都没测到。
            Assert.Contains(",", fractional.ToString(), StringComparison.Ordinal);
            Assert.Equal(baseline, BardModelHash.Compute(actions, GeneratedFacts.Gauge, PlanEventOrder.KindsInOrder));

            // 现行源那条路（默认重载）同样不能因为区域而变。
            Assert.Equal(BardModelHash.Current, BardModelHash.Compute());
        }
        finally
        {
            System.Globalization.CultureInfo.CurrentCulture = original;
        }
    }

    private static ulong ComputeWith(GeneratedGauge gauge) =>
        BardModelHash.Compute(BardActionTable.Actions, gauge, PlanEventOrder.KindsInOrder);

    // 哈希只读那 8 个字段（见 `BardModelHash.Compute`）；其余字段照抄，保证"只改了一个字节"。
    private static BardActionSpec WithPotency(BardActionSpec spec, float potency) => new()
    {
        ActionId = spec.ActionId,
        Kind = spec.Kind,
        Potency = potency,
        RecastMs = spec.RecastMs,
        Charges = spec.Charges,
        RecastGroup = spec.RecastGroup,
        CastMs = spec.CastMs,
        AnimationLockMs = spec.AnimationLockMs
    };
}
