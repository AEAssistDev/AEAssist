using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// **机制数值侧的门**：GCD 速度、诗心上限、Muse 乘子、灵魂之声增量。
///
/// <para>
/// 这一组补的是第八轮评审判 FAIL 时点出的那半边：15 次变异里穿透的 4 条
/// （GCD 速度、歌到期、诗心上限、Muse 乘子）**全部落在机制数值侧**，而穿透的原因不是代码写错，
/// 是**没有测试看着那几个数**。一条"把 4% 改成 3% 也照样绿"的测试等于没有。
/// </para>
/// <para>
/// 判据一律是**手算的绝对值**，不是"两次调用相等"：后者只能证明实现自洽。
/// 每个数都写出出处（官方词条 / 世界侧同名实现），改数时那个出处会一起红。
/// </para>
/// </summary>
public sealed class BardMechanicsNumberTests
{
    /// <summary>
    /// **军神在唱时 GCD 按诗心 4%/层加速**：1/2/3/4 层分别 ×0.96 / ×0.92 / ×0.88 / ×0.84。
    ///
    /// <para>
    /// 手算（基准 2 500 ms）：1 层 2 400、2 层 2 300、3 层 2 200、4 层 2 100。
    /// 把 4% 改成 3%（或改成"每层 3%"那条**错的**官方读数）在这里全会红。
    /// </para>
    /// <para>
    /// 这条同时钉住"读的是**当前**诗心"：唱完歌的那一刻诗心是 0（`SingSong` 归零），
    /// 所以第一发 GCD 不打折；攒到层数之后才打折。世界侧同一份算术在
    /// `BardGaugeModel.ActionSpeedMultiplier`。
    /// </para>
    /// </summary>
    [Fact]
    public void ArmysPaeonSpeedsTheGcdByFourPercentPerRepertoireStack()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        Assert.True(kernel.Apply(state, PlanAction.Of(116, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));

        // 每档的诗心层数 → 期望的 GCD 时长（2 500 × 乘数）。
        foreach (var (stacks, expectedGcdMs) in new[] { (0, 2_500L), (1, 2_400L), (2, 2_300L), (3, 2_200L), (4, 2_100L) })
        {
            var staged = state.Clone();
            staged.SetGauge(PlanGaugeField.Repertoire, stacks, PlannerClock.UnknownMs, PlanFactStamp.Applied);

            // 静态乘数先单独验一次（把"乘子算错"与"乘子没被用上"分开）。
            var multiplier = BardMechanics.ActionSpeedMultiplier(staged);
            Assert.Equal(expectedGcdMs / 2_500f, multiplier, 4);

            // 再验它真的被 `Apply` 用上了。
            var ready = staged.Clone();
            while (!ready.IsGcdReady || ready.AnimationLockRemainingMs > 0)
            {
                if (!kernel.AdvanceToNextEvent(ready, 120_000, out var next, out _))
                    Assert.Fail("the GCD must come back inside the horizon");
                ready = next;
            }

            Assert.True(kernel.Apply(ready, PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self), out var after, out _));
            Assert.Equal(expectedGcdMs, after.GcdDurationMs);
            Assert.Equal(expectedGcdMs, after.GcdRemainingMs);
        }
    }

    /// <summary>
    /// **Muse 的速度曲线是 1% / 2% / 4% / 12%，不是每层 3%。**
    ///
    /// <para>
    /// 手算（基准 2 500 ms）：1 层 ×0.99 = 2 475、2 层 ×0.98 = 2 450、3 层 ×0.96 = 2 400、4 层 ×0.88 = 2 200。
    /// 那条广为流传的"每层 3%"在这里会给出 2 425 / 2 350 / 2 275 / 2 200——前三档全红，
    /// 而第四档巧合相等（所以**只测 4 层是没用的**，这正是这条测试必须逐档跑的理由）。
    /// </para>
    /// <para>
    /// Muse 只在**离开**军神之后才有，所以这里先把歌停掉（推进过 45 秒）再发加护。
    /// </para>
    /// </summary>
    [Fact]
    public void MuseSpeedCurveIsNotThreePercentPerStack()
    {
        foreach (var (stacks, expectedMilli) in BuildMuseCurve())
        {
            var state = StoppedSongState();
            BardMechanics.GrantMuse(ref state, stacks, state.NowMs);

            Assert.Equal(stacks, BardMechanics.GaugeOf(state, PlanGaugeField.MuseStacks));
            Assert.Equal((int)BardMechanics.MuseDurationMs, BardMechanics.GaugeOf(state, PlanGaugeField.MuseRemainingMs));

            var multiplier = BardMechanics.ActionSpeedMultiplier(state);
            Assert.Equal(expectedMilli / 1_000_000f, multiplier, 6);

            var kernel = new BardPlanningKernel(120_000);
            var ready = state.Clone();
            while (!ready.IsGcdReady || ready.AnimationLockRemainingMs > 0)
            {
                if (!kernel.AdvanceToNextEvent(ready, 120_000, out var next, out _))
                    Assert.Fail("the GCD must come back inside the horizon");
                ready = next;
            }

            Assert.True(kernel.Apply(ready, PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self), out var after, out _));
            Assert.Equal((long)Math.Round(2_500 * (expectedMilli / 1_000_000f)), after.GcdDurationMs);
        }
    }

    /// <summary>
    /// 诗心上限按歌分：军神 4、放浪神 3、贤者 0。满层不阻止获得事件给灵魂之声。
    /// 手算：连续获得 9 次诗心，层数到上限，但灵魂之声仍为 9 × 5 = 45。
    /// 官方 Soul Voice 特性与本地 FFLogs 满层量谱事件共同支持此预期。
    /// </summary>
    [Fact]
    public void RepertoireCapFollowsTheSongButDoesNotStopSoulVoice()
    {
        Assert.Equal(4, BardMechanics.MaxRepertoireFor(BardMechanics.SongArmysPaeon));
        Assert.Equal(3, BardMechanics.MaxRepertoireFor(BardMechanics.SongWanderersMinuet));
        Assert.Equal(0, BardMechanics.MaxRepertoireFor(BardMechanics.SongMagesBallad));

        foreach (var (songActionId, cap) in new[] { (116, 4), (3559, 3) })
        {
            var state = default(PlannerState);
            state.NowMs = 0;
            state.CombatEndMs = 120_000;
            state.SetGauge(PlanGaugeField.SoulVoice, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
            state.SetGauge(PlanGaugeField.Repertoire, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
            state.SetGauge(PlanGaugeField.ActiveSong, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
            Assert.True(BardActionTable.Find(songActionId) is not null);

            BardMechanics.SingSong(ref state, BardMechanics.SongOf(SingAndRead(songActionId)), 0);

            for (var grant = 0; grant < 9; grant++)
                BardMechanics.GrantRepertoire(ref state, 1, 0);

            Assert.Equal(cap, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
            Assert.Equal(45, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));
        }
    }

    /// <summary>
    /// **灵魂之声每层诗心 +5，上限 100。**
    ///
    /// <para>
    /// 手算：给 30 层 → 灵魂之声 100（钳住），诗心仍受歌的上限约束。
    /// 把 +5 写成 +10 或去掉上限都会在这里红。
    /// </para>
    /// </summary>
    [Fact]
    public void SoulVoiceGrowsFivePerRepertoireAndClampsAtOneHundred()
    {
        Assert.Equal(5, BardMechanics.SoulVoicePerRepertoire);
        Assert.Equal(100, BardMechanics.MaxSoulVoice);

        // 灵魂之声按获得事件计数，独立于诗心可见层数上限。
        var state = StoppedSongState();
        BardMechanics.SingSong(ref state, BardMechanics.SongArmysPaeon, state.NowMs);

        for (var grant = 0; grant < 30; grant++)
            BardMechanics.GrantRepertoire(ref state, 1, state.NowMs);

        Assert.Equal(4, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
        Assert.Equal(100, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));

        // 直接抬到上限附近再给一层：钳在 100。
        var nearCap = state.Clone();
        nearCap.SetGauge(PlanGaugeField.SoulVoice, 98, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        nearCap.SetGauge(PlanGaugeField.Repertoire, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        BardMechanics.GrantRepertoire(ref nearCap, 1, state.NowMs);
        Assert.Equal(100, BardMechanics.GaugeOf(nearCap, PlanGaugeField.SoulVoice));

        // 灵魂之声自身的 100 上限仍然有效。
        var atCap = state.Clone();
        atCap.SetGauge(PlanGaugeField.SoulVoice, 100, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        atCap.SetGauge(PlanGaugeField.Repertoire, 4, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        BardMechanics.GrantRepertoire(ref atCap, 1, state.NowMs);
        Assert.Equal(4, BardMechanics.GaugeOf(atCap, PlanGaugeField.Repertoire));
        Assert.Equal(100, BardMechanics.GaugeOf(atCap, PlanGaugeField.SoulVoice));
    }

    /// <summary>
    /// **贤者歌的诗心不加层数，但灵魂之声照样 +5，且把碎心箭那一组复唱减 7.5 秒。**
    ///
    /// <para>
    /// 这是三首歌里唯一"诗心不显示层数"的那种，也是唯一会改复唱的那种。把三条压成一条
    /// （例如"贤者也加层"或"减复唱对三首歌都生效"）在读数上只会表现为资源多一点，看不出原因。
    /// </para>
    /// <para>
    /// 手算（R1.2 起按 80% 的求积而不是 4/5 网格）：一首贤者歌判 14 次
    /// （3..42 秒，45.0 秒那次是到期不判），求积在 <c>ordinal = 1..14</c> 上给
    /// <c>floor(14 × 0.8) = 11</b> 次命中 ⇒ 灵魂之声 <c>11 × 5 = 55</c>、诗心恒 0。
    /// </para>
    /// <para>
    /// <b>旧读数是 12 次（60）。</b>差的这一次不是"少给了资源"，而是旧网格
    /// <c>tick % 5 &lt; 4</c> 的序号从 0 起、于是<b>第一次判定就给</b>；求积的 floor 相位与
    /// 鹰眼那条"每第 N 次"一致（先攒后给）。11/14 = 78.6% 比 12/14 = 85.7% 更接近 80%，
    /// 也就是说这次改动把长期频率修得更准而不是更松。
    /// </para>
    /// </summary>
    [Fact]
    public void MagesBalladGrantsSoulVoiceWithoutStacksAndShortensTheBloodletterGroup()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        Assert.True(kernel.Apply(state, PlanAction.Of(110, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));

        var groupIndex = state.IndexOfRecastGroup(BardActionTable.BloodletterRecastGroup);
        Assert.True(groupIndex >= 0);
        var chargesBefore = state.RecastGroups[groupIndex].Charges;

        Assert.True(kernel.Apply(state, PlanAction.Of(114, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));
        Assert.Equal(BardMechanics.SongMagesBallad, BardMechanics.SongOf(state));
        Assert.Equal(0, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));

        while (BardMechanics.SongOf(state) != 0)
        {
            if (!kernel.AdvanceToNextEvent(state, 120_000, out var next, out _))
                Assert.Fail("the song should expire inside the horizon");
            state = next;
        }

        // 判定次数仍是 14（"判了几次"与"中了几次"是两件事，`GlobalProcTicks` 记的是前者）。
        Assert.Equal(14, BardMechanics.GaugeOf(state, PlanGaugeField.GlobalProcTicks));
        Assert.Equal(0, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
        Assert.Equal(55, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));

        // 碎心箭那一组被减了复唱：层数回到满层。
        Assert.Equal(3, state.RecastGroups[groupIndex].Charges);
        Assert.True(state.RecastGroups[groupIndex].Charges > chargesBefore);
    }

    /// <summary>
    /// **Muse 只持续 10 秒、Ethos 只持续 30 秒，到期层数归零。**
    ///
    /// <para>
    /// 手算：t=0 发 4 层加护 → 10 000 ms 时剩余 0 且层数 0；Ethos 同理 30 000 ms。
    /// "剩余 0 但还有 4 层"是这一族最典型的假读数（层数被当成永久），
    /// 而它会让加速在到期后继续生效。
    /// </para>
    /// </summary>
    [Fact]
    public void MuseAndEthosExpireAndDropTheirStacks()
    {
        Assert.Equal(10_000, BardMechanics.MuseDurationMs);
        Assert.Equal(30_000, BardMechanics.EthosDurationMs);

        var kernel = new BardPlanningKernel(120_000);
        var state = StoppedSongState();
        state.Enemies[0] = new PlanEnemySlot
        {
            Identity = PlanTargetId.For(7UL, 1),
            Hp = 1_000_000,
            MaxHp = 1_000_000,
            IsTargetable = true,
            Stamp = PlanFactStamp.Applied
        };
        state.EnemyCount = 1;

        BardMechanics.GrantMuse(ref state, 4, 0);
        state.SetGauge(PlanGaugeField.EthosStacks, 3, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        state.SetGauge(PlanGaugeField.EthosRemainingMs, (int)BardMechanics.EthosDurationMs, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        // 到 9 ms 之后（剩 1 ms）：两者都还活着。时间锚在 `state.NowMs` 上，不写死绝对值。
        var alive = state.Clone();
        BardMechanics.AdvanceTo(ref alive, state.NowMs + 9_999);
        Assert.Equal(4, BardMechanics.GaugeOf(alive, PlanGaugeField.MuseStacks));
        Assert.Equal(1, BardMechanics.GaugeOf(alive, PlanGaugeField.MuseRemainingMs));
        Assert.Equal(3, BardMechanics.GaugeOf(alive, PlanGaugeField.EthosStacks));

        // 再加 1 ms：加护到期，层数与剩余一起归零；Ethos 还在（它还有 20 秒）。
        var museGone = state.Clone();
        BardMechanics.AdvanceTo(ref museGone, state.NowMs + 10_000);
        Assert.Equal(0, BardMechanics.GaugeOf(museGone, PlanGaugeField.MuseStacks));
        Assert.Equal(0, BardMechanics.GaugeOf(museGone, PlanGaugeField.MuseRemainingMs));
        Assert.Equal(1f, BardMechanics.ActionSpeedMultiplier(museGone));
        Assert.Equal(3, BardMechanics.GaugeOf(museGone, PlanGaugeField.EthosStacks));

        // 到 30 秒：Ethos 也到期。
        var ethosGone = state.Clone();
        BardMechanics.AdvanceTo(ref ethosGone, state.NowMs + 30_000);
        Assert.Equal(0, BardMechanics.GaugeOf(ethosGone, PlanGaugeField.EthosStacks));
        Assert.Equal(0, BardMechanics.GaugeOf(ethosGone, PlanGaugeField.EthosRemainingMs));
    }

    /// <summary>
    /// **动作速度必须落到复唱组上，而不只是写进 `GcdDurationMs` 这个读数。**
    ///
    /// <para>
    /// 这条守的是一个真实存在过的缺陷（第九轮评审发现）：`Apply` 把速度写进
    /// <c>GcdDurationMs</c>（军神 4 层时 2 100），却把复唱组的单次复唱留在基准 2 500；
    /// 而"下一发能不能按"是由**复唱组的层数**决定的，于是速度**算完就被门禁原样盖掉**。
    /// </para>
    /// <para>
    /// 症状是这一族里最难查的那种：`GcdDurationMs` 报 2 100、`GcdRemainingMs` 也报 2 100，
    /// 所有"技能速度有没有被建模"的读数都说有；而实际 GCD 间隔是 2 500，
    /// 整场 GCD 数少 16%，世界那边 2 100 就能按。手算：4 层诗心 ⇒ 2 500 × 0.84 = 2 100。
    /// </para>
    /// <para>
    /// 同时钉住"不是二次缩放"：基准必须读事实表的 <c>GcdSlotMs</c>，不能拿上一发的
    /// <c>GcdDurationMs</c> 再乘一次速度（那会得到 2 500 × 0.84² = 1 764）。
    /// </para>
    /// </summary>
    [Fact]
    public void ActionSpeedLandsOnTheRecastGroupNotJustTheGcdReadout()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        BardMechanics.SingSong(ref state, BardMechanics.SongArmysPaeon, 0);
        state.SetGauge(PlanGaugeField.Repertoire, 4, PlannerClock.UnknownMs, PlanFactStamp.Applied);

        var gcdAction = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.Apply(state, gcdAction, out var after, out var effectiveAtMs));

        var groupIndex = after.IndexOfRecastGroup(BardActionTable.GcdRecastGroup);
        Assert.True(groupIndex >= 0);

        // 三个读数必须是同一个数：复唱组、GCD 时长、GCD 剩余。
        Assert.Equal(2_100, after.RecastGroups[groupIndex].PerChargeMs);
        Assert.Equal(2_100, after.GcdDurationMs);
        Assert.Equal(2_100, after.GcdRemainingMs);

        // 而且第二发 GCD 在 2 100 时**真的**合法（不是只有读数好看）。
        var atReady = after.Clone();
        BardMechanics.AdvanceTo(ref atReady, effectiveAtMs + 2_100);
        Assert.Equal(0, atReady.AnimationLockRemainingMs);
        Assert.True(kernel.IsLegal(atReady, gcdAction, out var why), why);

        // 早 1 ms 不合法（边界必须精确，不能"差不多就放行"）。
        var tooEarly = after.Clone();
        BardMechanics.AdvanceTo(ref tooEarly, effectiveAtMs + 2_099);
        Assert.False(kernel.IsLegal(tooEarly, gcdAction, out _));

        // 没有加速时是基准 2 500（第二条：不是二次缩放，也不是"永远 2100"）。
        var plain = kernel.CreateStart();
        Assert.True(kernel.Apply(plain, gcdAction, out var plainAfter, out _));
        var plainGroup = plainAfter.RecastGroups[plainAfter.IndexOfRecastGroup(BardActionTable.GcdRecastGroup)];
        Assert.Equal(2_500, plainGroup.PerChargeMs);
        Assert.Equal(2_500, plainAfter.GcdDurationMs);
    }

    /// <summary>
    /// **速度变化时复唱组能来回切换**：加速到期后 GCD 必须回到基准，不能"一旦在加速里建出来就永远回不去"。
    ///
    /// <para>
    /// 世界侧那本账在 <c>UseRecastCharge</c> 里专门写了这一条（加护 10 秒到期之后 GCD 仍是 2 200
    /// 是旧的真实缺陷）。这里用同一发动作在两档速度下各打一次，断言复唱组的单次复唱跟着变回来。
    /// </para>
    /// </summary>
    [Fact]
    public void TheRecastGroupFollowsSpeedBothWays()
    {
        var kernel = new BardPlanningKernel(120_000);

        // ① 加速档：军神 + 4 层诗心 ⇒ 2 100。
        var fast = kernel.CreateStart();
        BardMechanics.SingSong(ref fast, BardMechanics.SongArmysPaeon, 0);
        fast.SetGauge(PlanGaugeField.Repertoire, 4, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        Assert.True(kernel.Apply(fast, PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self), out fast, out _));
        Assert.Equal(2_100, fast.RecastGroups[fast.IndexOfRecastGroup(BardActionTable.GcdRecastGroup)].PerChargeMs);

        // ② 同一份状态上把诗心清掉（等价于加速消失），再打一发 ⇒ 复唱组回到 2 500。
        var slow = fast.Clone();
        slow.SetGauge(PlanGaugeField.Repertoire, 0, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        while (!slow.IsGcdReady || slow.AnimationLockRemainingMs > 0)
        {
            if (!kernel.AdvanceToNextEvent(slow, 200_000, out var next, out _))
                Assert.Fail("the GCD must come back inside the horizon");
            slow = next;
        }

        Assert.True(kernel.Apply(slow, PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self), out var slowAfter, out _));
        Assert.Equal(2_500, slowAfter.RecastGroups[slowAfter.IndexOfRecastGroup(BardActionTable.GcdRecastGroup)].PerChargeMs);
        Assert.Equal(2_500, slowAfter.GcdDurationMs);
    }

    /// <summary>
    /// **多充能组在中途用掉一层时，正在恢复的那一层不受影响。**
    ///
    /// <para>
    /// 失血箭一族是 3 层 / 15 秒。用掉第一层之后下一层在 15 000 就绪；如果在这条资源条
    /// **正在恢复的过程中**（例如 t = 2 500）再用掉一层，那次恢复的时刻必须原地不动
    /// ——它记的是"这一层什么时候好"，与"后来又用掉一层"无关。
    /// </para>
    /// <para>
    /// 手算：t=0 用掉一层 ⇒ 2 层、下一层 15 000。t=2 500 再用一层 ⇒ 1 层、下一层**仍是 15 000**
    /// （已攒 2 500），此后 15 000 补到 2 层、30 000 补满 3 层。
    /// </para>
    /// <para>
    /// 这条针对的是"由 <c>(Charges, NextChargeAtMs)</c> 反推已攒进度"那段算术里最容易被漏掉的一半：
    /// 只按 <c>Charges × PerCharge</c> 估进度（丢掉 <c>NextChargeAtMs</c> 里那 2 500 的零头）
    /// 会把下一层推到 17 500，晚 2 500 ms。整条资源条会永久慢半拍，而所有"层数对不对"的断言仍然全绿。
    /// </para>
    /// </summary>
    [Fact]
    public void UsingAChargeMidRecoveryDoesNotDisturbTheChargeInFlight()
    {
        var kernel = new BardPlanningKernel(300_000);
        var state = kernel.CreateStart();
        var groupIndex = state.IndexOfRecastGroup(BardActionTable.BloodletterRecastGroup);
        Assert.True(groupIndex >= 0);

        var bloodletter = PlanAction.Of(110, PlanActionKind.Ogcd, PlanTarget.Self);
        var heavyShot = PlanAction.Of(97, PlanActionKind.Gcd, PlanTarget.Self);

        // t = 0：用掉一层 ⇒ 2 层，下一层 15 000。
        Assert.True(kernel.Apply(state, bloodletter, out state, out _));
        Assert.Equal(2, state.RecastGroups[groupIndex].Charges);
        Assert.Equal(15_000, state.RecastGroups[groupIndex].NextChargeAtMs);

        // 推到 t = 2 500（一个 GCD 边界，于是这条资源条处于"正在恢复"的半途）。
        Assert.True(kernel.Apply(state, heavyShot, out state, out _));
        while (state.NowMs < 2_500)
        {
            if (!kernel.AdvanceToNextEvent(state, 300_000, out var next, out _))
                Assert.Fail("the GCD boundary must arrive inside the horizon");
            state = next;
        }

        Assert.Equal(2_500, state.NowMs);
        Assert.Equal(15_000, state.RecastGroups[groupIndex].NextChargeAtMs);

        // 在半途用掉一层：层数 2 → 1，而**下一层的时刻不动**（它不因为"又用掉一层"而推后）。
        Assert.True(kernel.Apply(state, bloodletter, out state, out _));
        Assert.Equal(1, state.RecastGroups[groupIndex].Charges);
        Assert.Equal(
            15_000,
            state.RecastGroups[groupIndex].NextChargeAtMs);

        // 于是 15 000 补一层、30 000 补满——不是 17 500 与 32 500。
        var at15000 = state.Clone();
        BardMechanics.AdvanceTo(ref at15000, 15_000);
        Assert.Equal(2, at15000.RecastGroups[groupIndex].Charges);
        Assert.Equal(30_000, at15000.RecastGroups[groupIndex].NextChargeAtMs);

        var at30000 = state.Clone();
        BardMechanics.AdvanceTo(ref at30000, 30_000);
        Assert.Equal(3, at30000.RecastGroups[groupIndex].Charges);
        Assert.Equal(PlannerClock.UnknownMs, at30000.RecastGroups[groupIndex].NextChargeAtMs);
    }

    /// <summary>九天连箭在贤者歌内即时给灵魂之声并推进复唱，与自然诗心同义。</summary>
    [Fact]
    public void EmpyrealInBalladGrantsSoulVoiceAndAdvancesRecastImmediately()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        BardMechanics.SingSong(ref state, BardMechanics.SongMagesBallad, 0);
        Assert.True(kernel.Apply(state, PlanAction.Of(110, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));
        BardMechanics.AdvanceTo(ref state, 600);
        var group = state.IndexOfRecastGroup(BardActionTable.BloodletterRecastGroup);
        Assert.Equal(15_000, state.RecastGroups[group].NextChargeAtMs);
        var action = PlanAction.Of(3558, PlanActionKind.Ogcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(state, action, out _));
        Assert.True(kernel.Apply(state, action, out state, out _));
        Assert.Equal(7_500, state.RecastGroups[group].NextChargeAtMs);
        Assert.Equal(5, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));
        Assert.Equal(0, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
    }

    /// <summary>纷乱箭与鹰眼同存时，两个合法武器技能分别消耗二者，第三个不可用。</summary>
    [Theory]
    [InlineData(7409)]
    [InlineData(16494)]
    public void BarrageConsumesOnlyItsOwnStatusBeforeHawksEye(int actionId)
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        state.SelfStatusCount = 2;
        state.SelfStatuses[0] = new PlanStatusSlot { StatusId = 128, ExpiresAtMs = 10_000, Stamp = PlanFactStamp.Observed };
        state.SelfStatuses[1] = new PlanStatusSlot { StatusId = 3861, ExpiresAtMs = 30_000, Stamp = PlanFactStamp.Observed };
        var action = PlanAction.Of(actionId, PlanActionKind.Gcd, PlanTarget.Self);
        Assert.True(kernel.IsLegal(state, action, out _));
        Assert.True(kernel.Apply(state, action, out state, out _));
        Assert.Equal(-1, BardMechanics.IndexOfSelfStatus(state, 128));
        Assert.True(BardMechanics.IndexOfSelfStatus(state, 3861) >= 0);
        BardMechanics.AdvanceTo(ref state, 2_500);
        Assert.True(kernel.IsLegal(state, action, out _));
        Assert.True(kernel.Apply(state, action, out state, out _));
        Assert.Equal(-1, BardMechanics.IndexOfSelfStatus(state, 3861));
        BardMechanics.AdvanceTo(ref state, 5_000);
        Assert.False(kernel.IsLegal(state, action, out _));
    }

    // Muse 曲线的期望值（千分比的乘数 ×1 000 000 便于用整数断言）。
    private static (int Stacks, int ExpectedMilli)[] BuildMuseCurve() =>
        [(1, 990_000), (2, 980_000), (3, 960_000), (4, 880_000)];

    // 一个"没在唱歌、没有加护"的状态：Muse 只在离开军神之后才有，所以数值测试从它开始。
    private static PlannerState StoppedSongState()
    {
        var kernel = new BardPlanningKernel(120_000);
        var state = kernel.CreateStart();
        Assert.True(kernel.Apply(state, PlanAction.Of(116, PlanActionKind.Ogcd, PlanTarget.Self), out state, out _));
        BardMechanics.AdvanceTo(ref state, 46_000);
        Assert.Equal(0, BardMechanics.SongOf(state));
        Assert.Equal(0, BardMechanics.GaugeOf(state, PlanGaugeField.MuseStacks));
        return state;
    }

    // 只为拿到"这首歌是哪个量谱枚举值"：走内核自己那条路，而不是在测试里写第二份映射。
    private static PlannerState SingAndRead(int songActionId)
    {
        var state = default(PlannerState);
        Assert.True(BardActionTable.Find(songActionId) is not null);
        var effects = BardActionTable.Find(songActionId)!.GaugeEffects;
        foreach (var effect in effects)
        {
            if (effect.Kind == "set" && effect.Field == "active-song")
                state.SetGauge(PlanGaugeField.ActiveSong, effect.Value, PlannerClock.UnknownMs, PlanFactStamp.Applied);
        }

        return state;
    }
}
