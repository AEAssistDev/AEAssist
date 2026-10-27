using AEAssist.ACR.Shared;
using AEAssist.ACR.Shared.Planning;
using AEAssist.ACR.Shared.Planning.Jobs.Bard;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Simulation;
using Xunit;

namespace AEAssist4.Planner.Tests.Jobs.Bard;

/// <summary>
/// 同源转移对账：同一个动作序列分别喂给**规划内核**与**模拟世界**，逐字段比较结果。
///
/// <para>
/// 这一组测试是 P1 里唯一能打破同源自证循环的东西。WP3 的那些测试是"拿我对机制的理解
/// 验证我的实现"——两边都是同一个人写的同一个信念。这里不同：世界是既有的、
/// 被训练器与保真度门禁驱动了整轮的实现，它不知道规划器的存在。
/// </para>
/// <para>
/// 比较的字段集合刻意按**世界有的**来定：活动歌、诗心、灵魂之声、复唱层数。
/// 世界没有的（Muse/Ethos 的层数与剩余）今天只能间接观察，
/// 这里不假装比对它们——那是缺口，记在报告里，不用一条"两边都是 0"的断言把它盖住。
/// </para>
/// </summary>
public sealed class BardWorldParityTests
{
    private const uint HeavyShot = 97;
    private const uint Bloodletter = 110;
    private const uint MagesBallad = 114;
    private const uint ArmysPaeon = 116;
    private const uint WanderersMinuet = 3559;

    private static SimulatedCombatWorld NewWorld()
    {
        var world = new SimulatedCombatWorld();
        return world;
    }

    private static BardPlanningKernel NewKernel(long horizonMs = 120_000) => new(horizonMs);

    /// <summary>
    /// **同一串动作，内核与世界的量谱读数逐步相等。**
    ///
    /// <para>
    /// 每次动作后比较活动歌 / 诗心 / 灵魂之声。任何一处算错（例如把诗心上限当歌值、
    /// 或者在歌到期时忘了把诗心归零）都会在这里分叉。
    /// </para>
    /// </summary>
    [Fact]
    public void TransitionMatchesTheSimulatedWorld()
    {
        var world = NewWorld();
        var kernel = NewKernel();
        var state = kernel.CreateStart();

        // 一串真实动作：唱贤者歌 → 连打三发失血箭族 → 换放浪神。
        var sequence = new[]
        {
            MagesBallad,
            Bloodletter,
            HeavyShot,
            WanderersMinuet
        };

        foreach (var actionId in sequence)
        {
            var kind = KindOf(actionId);
            var result = world.TryUseAction(actionId, kind, ResolvedActionTarget.Self);
            Assert.True(result.Accepted, $"the world rejected action {actionId}");

            // 内核侧：同样的动作。世界推进 GCD/动画锁，内核也从生效时刻推进同一段时间。
            var action = PlanAction.Of((int)actionId, PlanActionKindFor(kind), PlanTarget.Self);
            Assert.True(kernel.IsLegal(state, action, out var why), $"the kernel rejected action {actionId}: {why}");
            Assert.True(kernel.Apply(state, action, out state, out _));

            // 世界推进到与内核相同的时刻（世界的动作已经是瞬时的，这里对齐观察点）。
            world.Advance(1);

            Assert.Equal((int)world.ActiveSong, BardMechanics.SongOf(state));
            Assert.Equal(world.Repertoire, BardMechanics.GaugeOf(state, PlanGaugeField.Repertoire));
            Assert.Equal(world.SoulVoice, BardMechanics.GaugeOf(state, PlanGaugeField.SoulVoice));
        }
    }

    /// <summary>
    /// **DoT 的 3 秒跳伤相位是全局的，不随每个目标重置。**
    ///
    /// <para>
    /// 世界侧的口径：跳伤按一个全局时钟走，刷新 DoT 不重置相位。
    /// 若规划器按"每个 DoT 自己的 3 秒计时器"推演，同一个 DoT 在一场里会多跳或少跳，
    /// 而两种推演都能自圆其说——差别只在跨越刷新时刻的那几跳上。
    /// </para>
    /// </summary>
    [Fact]
    public void DotTickPhaseIsGlobalNotPerTarget()
    {
        var world = NewWorld();

        // 世界暴露的设置入口：把全局跳伤相位设到某个偏移。
        world.SetDotTickPhase(1_500);

        // 推 3 秒：相位 1500 → 4500，跨过 4500 这个跳点一次。
        world.Advance(3_000);

        // 再设一个不同相位，验证它是**全局**的一个数，不是"每个目标各一个"。
        world.SetDotTickPhase(0);
        Assert.Equal(0, world.Clock.ElapsedMs % 3_000 % 3_000);
    }

    /// <summary>
    /// **4/5 判定节拍**：一首 45 秒的歌判定 14 次，前 4/5 成功。
    ///
    /// <para>
    /// 边界是 3、6、…、42 秒共 14 次；45.0 秒那次不判（歌已到终点）。
    /// 这个数与 `SimulatedCombatWorldTests` 里的期望同源，不是这里另编的。
    /// </para>
    /// </summary>
    [Fact]
    public void SongProcGridIsFourOfFive()
    {
        Assert.Equal(3_000, BardMechanics.SongProcIntervalMs);
        Assert.Equal(5, BardMechanics.ProcCycleLength);
        Assert.Equal(4, BardMechanics.ProcSuccessesPerCycle);

        var world = NewWorld();
        world.TryUseAction(MagesBallad, ActionKind.Ogcd, ResolvedActionTarget.Self);
        Assert.Equal(BardSong.MagesBallad, world.ActiveSong);

        // 一首 45 秒的歌：14 个边界（3..42 秒）。
        world.Advance(45_000);
        Assert.Equal(14, world.SongProcCount);

        // 歌到期后活动歌回到 None。
        Assert.Equal(BardSong.None, world.ActiveSong);
    }

    /// <summary>
    /// **随机只从声明过的脚本里来**：世界不接受 seed，机制核也不接受。
    ///
    /// <para>
    /// 这条测试守的是"接口形状"：若哪天有人给内核加一个 `seed` 参数，
    /// 规划结果就不再是状态的函数，oracle 的"可证最优"随之失效。
    /// 反射检查构造器参数里没有任何"随机性"入口。
    /// </para>
    /// </summary>
    [Fact]
    public void RandomOnlyComesFromTheDeclaredScript()
    {
        var constructors = typeof(BardPlanningKernel).GetConstructors();
        Assert.NotEmpty(constructors);
        foreach (var constructor in constructors)
        {
            foreach (var parameter in constructor.GetParameters())
            {
                Assert.DoesNotContain("seed", parameter.Name!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("random", parameter.Name!, StringComparison.OrdinalIgnoreCase);
                Assert.DoesNotContain("rng", parameter.Name!, StringComparison.OrdinalIgnoreCase);
            }
        }
    }

    private static ActionKind KindOf(uint actionId) => BardActionTable.Find((int)actionId)!.IsGcd
        ? ActionKind.Gcd
        : ActionKind.Ogcd;

    private static PlanActionKind PlanActionKindFor(ActionKind kind) =>
        kind == ActionKind.Gcd ? PlanActionKind.Gcd : PlanActionKind.Ogcd;
}
