using System.Runtime.CompilerServices;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **容量门禁**：每一张固定容量表都必须装得下事实表声明的全部条目。
///
/// <para>
/// 这一组补的是 P1 评审 B3 里最难看的那一半：<c>PlanCapacity.RecastGroups</c> 曾经是 12、
/// 而诗人事实表有 22 个复唱组键，<c>CreateStart</c> 遇到表满就 <c>break</c>——于是 10 个组
/// （含 1 秒复唱的 Perfect Pitch 与 Radiant Finale）在推演里**没有冷却**，可以连打，
/// 而状态、收益、事件三类断言全都不会红。
/// </para>
/// <para>
/// <c>PlanCapacity</c> 的注释当时就引用了一条叫
/// <c>EveryRecastGroupInTheFactTableIsRepresentable</c> 的门禁测试——**它并不存在**。
/// 一条写在注释里、代码里没有的测试比没有测试更糟：它让人以为这一格已经被看着了。
/// 所以本文件把那三扇门真的建出来，并且每一条都从**事实表**出发数，而不是从容量常量出发。
/// </para>
/// <para>
/// 判据的形状与"写满了 vs 域正好这么大"同源：这里问的不是"容量够不够大"，
/// 而是"事实表里有没有任何一条，在状态里**找不到对应的格子**"。
/// </para>
/// </summary>
public sealed class BardCapacityGateTests
{
    /// <summary>
    /// **事实表里的每一个复唱组键在起点状态里都有格子**，且起点不会因为表满而抛。
    ///
    /// <para>
    /// 两侧都数：左边是事实表按 <see cref="BardActionTable.GroupKeyOf"/> 归并出来的不同组键数，
    /// 右边是 <see cref="PlannerState.RecastGroupCount"/>。相等还不够——还要逐键查得到，
    /// 因为"计数对但键错位"同样会让某一条动作没有冷却。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryRecastGroupInTheFactTableIsRepresentable()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();

        var universe = new SortedSet<int>();
        foreach (var spec in BardActionTable.Actions)
            universe.Add(BardActionTable.GroupKeyOf(spec));

        // 容量本身必须装得下（否则 `CreateStart` 已经抛了，上面那一行就到不了）。
        Assert.True(
            universe.Count <= PlanCapacity.RecastGroups,
            $"the facts table declares {universe.Count} distinct recast groups but PlanCapacity.RecastGroups is "
            + $"{PlanCapacity.RecastGroups}; the state would silently lose cooldowns.");

        Assert.Equal(universe.Count, state.RecastGroupCount);

        foreach (var key in universe)
            Assert.True(state.IndexOfRecastGroup(key) >= 0, $"recast group {key} has no slot in the start state");

        // 每一条动作都必须落到一个**存在**的组上：`IndexOfRecastGroup` 返回 -1 的动作在内核里没有冷却。
        foreach (var spec in BardActionTable.Actions)
        {
            var groupKey = BardActionTable.GroupKeyOf(spec);
            var index = state.IndexOfRecastGroup(groupKey);
            Assert.True(index >= 0, $"action {spec.ActionId} ({spec.Key}) maps to recast group {groupKey}, which is missing");

            // 单次复唱与满层数也要一致：只建了格子但填了 0 复唱同样等于没冷却。
            Assert.Equal(spec.RecastMs, state.RecastGroups[index].PerChargeMs);
            Assert.Equal((byte)Math.Max(1, spec.Charges), state.RecastGroups[index].MaxCharges);
            Assert.Equal((byte)Math.Max(1, spec.Charges), state.RecastGroups[index].Charges);
        }
    }

    /// <summary>
    /// **事实表里的每一个量谱字段在起点状态里都有格子**，且容量装得下。
    ///
    /// <para>
    /// 诗人的字段集合由 <see cref="BardMechanics"/> 真正读到的那些定义（见
    /// <see cref="RequiredBardGaugeFields"/>）。<c>SetGauge</c> 在表满时**返回 false 而不抛**，
    /// 所以少一格不会被任何东西发现——那个量在推演里恒 0，依赖它的动作一律判不合法或算错收益。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryGaugeFieldInTheFactTableIsRepresentable()
    {
        var required = RequiredBardGaugeFields();
        Assert.True(
            required.Length <= PlanCapacity.GaugeSlots,
            $"{required.Length} bard gauge fields are required but PlanCapacity.GaugeSlots is {PlanCapacity.GaugeSlots}.");

        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();

        Assert.Equal(required.Length, start.GaugeSlotCount);

        foreach (var field in required)
        {
            var index = start.IndexOfGaugeField(field);
            Assert.True(index >= 0, $"gauge field {field} has no slot in the start state");
            Assert.True(start.GaugeSlots[index].Stamp.IsKnown, $"gauge field {field} starts out unreadable");
        }

        // 一张表里不许有重复字段：`IndexOfGaugeField` 只返回第一个，重复的那一格会永远没人写。
        Assert.Equal(start.GaugeSlotCount, start.GaugeSlots[..start.GaugeSlotCount].ToArray().Select(static slot => slot.Field).Distinct().Count());
    }

    /// <summary>
    /// **事实表里的每一条动作都要装得下**（<see cref="PlanCapacity.ActionUseCounters"/>）。
    ///
    /// <para>
    /// "第几次提交"是鹰眼这类 proc 的相位（R1.2 起按 <c>ProcPermille</c> 采样，不再是
    /// "每第 N 次"）。表满时 <see cref="PlannerState.RecordActionUse"/>
    /// 会抛——那是刻意的，但更早的一步是：容量得先够。
    /// </para>
    /// <para>
    /// <b>分母是全部动作，不是"声明了 proc 采样率的那几条"。</b> 这条测试曾经只数
    /// proc 门控的 7 条（容量当时是 16），于是"深搜走过 16 条不同动作就会抛"这件事
    /// 在门禁上完全看不见——实测 12 格视界的 216 次尝试里 204 次抛在
    /// `PlanCapacity.ActionUseCounters is 16`，症状是"计划一个都交不出来"。
    /// 计数的真实范围由 <see cref="TheUseCounterAdvancesForActionsWithoutStatuses"/> 钉住。
    /// </para>
    /// </summary>
    [Fact]
    public void EveryActionInTheFactTableIsRepresentable()
    {
        var actions = new SortedSet<int>();
        foreach (var spec in BardActionTable.Actions)
            actions.Add(spec.ActionId);

        Assert.NotEmpty(actions);
        Assert.True(
            actions.Count <= PlanCapacity.ActionUseCounters,
            $"{actions.Count} actions exist in the fact table but PlanCapacity.ActionUseCounters is "
            + $"{PlanCapacity.ActionUseCounters}; a search that walks more distinct actions than that throws.");

        // 起点是空表：没有任何动作被记过次数（"还没打过"与"打过 0 次"是同一个状态，不需要区分）。
        var kernel = new BardPlanningKernel(120_000);
        var start = kernel.CreateStart();
        Assert.Equal(0, start.ActionUseCount);
        foreach (var actionId in actions)
            Assert.Equal(0, start.ActionUseCountOf(actionId));
    }

    /// <summary>
    /// **动作提交次数表真的会推进，而且 proc 裁决真的按它取键。**
    ///
    /// <para>
    /// R1.2 之前这里断言"第 3 发才挂鹰眼"——那是 <c>EveryNthUse = 3</c> 的确定性节拍。
    /// 换成 <c>ProcPermille</c> 的概率采样之后，**"第几发挂"不再是契约**：同一份状态打三发，
    /// 每一发各按自己的键裁决，于是"连打三发正好挂一次"只是某一条世界线。
    /// </para>
    /// <para>
    /// 仍然要钉住的是：<b>计数照常推进</b>（<c>ActionUseCountOf</c> 三发之后是 3），
    /// 而<b>裁决的键含这个序号</b>——所以同一条状态在三个不同序号上会拿到三个（不必不同的）结果，
    /// 而**同一个序号重算一次必定拿到同一个结果**（求积档是确定性的）。
    /// 后半句才是这条测试的真作用：把键换成一个常数，它当场红。
    /// </para>
    /// </summary>
    [Fact]
    public void TheProcRhythmFollowsTheUseCounter()
    {
        var kernel = new BardPlanningKernel(30_000);
        var state = kernel.CreateStart();
        var burstShot = BardActionTable.Find(16495);
        Assert.NotNull(burstShot);
        Assert.Contains(burstShot!.AppliedStatuses, static status => status.ProcPermille == 350);

        var action = PlanAction.Of(16495, PlanActionKind.Gcd, PlanTarget.Self);

        // 三次提交：计数逐次推进（这一条与随机无关）。
        for (var use = 1; use <= 3; use++)
        {
            Assert.True(kernel.IsLegal(state, action, out var why), why);
            Assert.True(kernel.Apply(state, action, out var next, out _));
            Assert.Equal(use, next.ActionUseCountOf(16495));
            state = next;

            if (use < 3)
            {
                while (!state.IsGcdReady)
                {
                    if (!kernel.AdvanceToNextEvent(state, 30_000, out var advanced, out _))
                        Assert.Fail("the GCD must come back inside the horizon");
                    state = advanced;
                }
            }
        }

        // 键含序号：同一状态、同一时刻、不同序号 —— 求积档是**确定性低差异**的，
        // 所以"这 20 次给了几次"必须落在 20 × 350‰ = 7 的附近（差不超过 1）。
        // **这条断言防的正是"键退化成常数"**：真退化成一个常数，20 次要么全给要么全不给。
        var status3861 = burstShot!.AppliedStatuses.Single(static s => s.StatusId == 3861);
        var granted = 0;
        for (var ordinal = 1; ordinal <= 20; ordinal++)
        {
            var emitter = new PlanEventEmitter(null, 0, PlanRandomPolicy.Quadrature, PlanRandomOutcome.None);
            if (BardMechanics.JudgeProcForStatus(status3861, 1_000, ordinal, ref emitter))
                granted++;
        }

        Assert.InRange(granted, 6, 8);

        // floor 变体的相位与旧节拍一致：**第一次不给**、命中落在第 3 次
        // （floor(1·0.35)=0、floor(2·0.35)=0、floor(3·0.35)=1）。
        // ceil 变体会让第一发就白送一条 proc，于是每个动作的第一次提交都多一条 buff。
        var probes = new List<int>();
        for (var ordinal = 1; ordinal <= 3; ordinal++)
        {
            var probe = new PlanEventEmitter(null, 0, PlanRandomPolicy.Quadrature, PlanRandomOutcome.None);
            probes.Add(BardMechanics.JudgeProcForStatus(status3861, 1_000, ordinal, ref probe) ? 1 : 0);
        }

        Assert.Equal([0, 0, 1], probes);

        // 同一个序号重算一次必须同结果：求积档不许有隐藏状态（这条同时钉住"纯函数"）。
        for (var ordinal = 1; ordinal <= 20; ordinal++)
        {
            var first = new PlanEventEmitter(null, 0, PlanRandomPolicy.Quadrature, PlanRandomOutcome.None);
            var second = new PlanEventEmitter(null, 0, PlanRandomPolicy.Quadrature, PlanRandomOutcome.None);
            Assert.Equal(
                BardMechanics.JudgeProcForStatus(status3861, 1_000, ordinal, ref first),
                BardMechanics.JudgeProcForStatus(status3861, 1_000, ordinal, ref second));
        }
    }

    /// <summary>
    /// **声明了 proc 节拍的动作条数是具体的一个数，不是"一批"。**
    ///
    /// <para>
    /// <c>PlanCapacity.ActionUseCounters</c> 的注释写着"那 8 条动作"。一个写在注释里、没有测试
    /// 钉住的条数会在事实表变动后悄悄变成谎话——而这个仓已经在
    /// <c>EveryRecastGroupInTheFactTableIsRepresentable</c> 上踩过一次同样的坑
    /// （注释引用的门禁测试根本不存在）。所以这里把条数**从事实表数出来**并写成断言。
    /// </para>
    /// <para>
    /// 条数变了不是错——错的是注释与容量没跟着变。这条测试红的时候，要做的是三件事：
    /// 更新注释里的条数、确认容量仍装得下、确认新动作的节拍真的被 <c>RecordActionUse</c> 记上。
    /// </para>
    /// </summary>
    [Fact]
    public void ProcGatedActionCountMatchesTheCapacity()
    {
        var gated = new SortedSet<int>();
        foreach (var spec in BardActionTable.Actions)
        {
            foreach (var status in spec.AppliedStatuses)
            {
                if (status.ProcPermille > 0)
                {
                    gated.Add(spec.ActionId);
                    break;
                }
            }
        }

        // 事实表今天有 **7** 条带 proc 采样的动作，注释与容量都按这个数写。
        // 其中重射/迅捷箭是 20%，其余五条是 35%。
        Assert.Equal(7, gated.Count);
        Assert.Equal(
            [97, 106, 3560, 7406, 7407, 16495, 25783],
            gated.ToArray());
    }

    /// <summary>
    /// **"用了几次"对所有动作都成立，不只对"顺带挂了状态"的那些。**
    ///
    /// <para>
    /// `PlannerState.ActionUseCountOf` 的文档说的是"某个动作已经被成功提交了几次"。
    /// 早退分支曾经放在计数之前（`if (AppliedStatuses.Length == 0) return true;`），
    /// 于是 40 条动作里**没声明状态的 23 条**（含光明神的最终乐章 / 行吟 / 冲刺 / 全部减伤）
    /// 的计数恒为 0 —— 那句话对那 23 条是假的。
    /// </para>
    /// <para>
    /// 今天没有消费者会读错（声明节拍的 7 条都有状态），所以这是 must-fix 而不是 blocker；
    /// 但"用了几次"只有一个答案，不该因为"这一发顺带挂了什么"而改变——那正是本项目
    /// "两个问题压成一个值"那一族的形状。
    /// </para>
    /// </summary>
    [Fact]
    public void TheUseCounterAdvancesForActionsWithoutStatuses()
    {
        var kernel = new BardPlanningKernel(300_000);
        var state = kernel.CreateStart();

        // 行吟（7405）没有 `AppliedStatuses`。
        var troubadour = BardActionTable.Find(7405);
        Assert.NotNull(troubadour);
        Assert.Empty(troubadour!.AppliedStatuses);

        var action = PlanAction.Of(7405, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.Equal(0, state.ActionUseCountOf(7405));

        Assert.True(kernel.Apply(state, action, out state, out _));
        Assert.Equal(1, state.ActionUseCountOf(7405));

        // 复唱 90 秒，等过了再打第二发。
        //
        // **用一等动作 `PlanAction.Wait` 等，不借推进步。** `AdvanceToNextEvent` 现在
        // 不许在 GCD 就绪时跨过去（否则"站着不动让 DoT 自己跳"在搜索眼里比出一发更值钱），
        // 而这里的 GCD 一直就绪——它等的不是 GCD，是这一发自己的 90 秒复唱。
        // 等待正好是一等动作要回答的问题，所以夹具走那条路，而不是绕过门禁。
        var wait = PlanAction.Wait(91_000);
        Assert.True(kernel.IsLegal(state, wait, out var waitWhy), waitWhy);
        Assert.True(kernel.Apply(state, wait, out state, out _));
        Assert.Equal(91_000, state.NowMs);

        Assert.True(kernel.IsLegal(state, action, out var why), why);
        Assert.True(kernel.Apply(state, action, out state, out _));
        Assert.Equal(2, state.ActionUseCountOf(7405));

        // 有状态的那些照旧（不因为这次改动而多记或少记）。
        var heavyShot = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);
        while (!state.IsGcdReady || state.AnimationLockRemainingMs > 0)
        {
            if (!kernel.AdvanceToNextEvent(state, 400_000, out var next, out _))
                Assert.Fail("the GCD must come back");
            state = next;
        }

        Assert.True(kernel.Apply(state, heavyShot, out state, out _));
        Assert.Equal(1, state.ActionUseCountOf(97));
    }

    /// <summary>
    /// 诗人的量谱字段全集：**由内核真正读写的那些**定义，不是由枚举声明的那一堆。
    ///
    /// <para>
    /// 写死一份名单是一种"第二处记账"，但这一处是刻意的：它回答的是"起点必须初始化哪些字段"，
    /// 而枚举里可以合法地存在"本职业不用、留给第二职业"的成员。
    /// 新增字段时这里会红——那是期望的红，因为它同时要求 <see cref="BardPlanningKernel.CreateStart"/>
    /// 补上初始化。
    /// </para>
    /// </summary>
    private static PlanGaugeField[] RequiredBardGaugeFields() =>
    [
        PlanGaugeField.ActiveSong,
        PlanGaugeField.SongRemainingMs,
        PlanGaugeField.Repertoire,
        PlanGaugeField.SoulVoice,
        PlanGaugeField.MuseStacks,
        PlanGaugeField.MuseRemainingMs,
        PlanGaugeField.EthosStacks,
        PlanGaugeField.EthosRemainingMs,
        PlanGaugeField.CodaMage,
        PlanGaugeField.CodaArmy,
        PlanGaugeField.CodaWanderer,
        PlanGaugeField.GlobalProcTicks
    ];
}
