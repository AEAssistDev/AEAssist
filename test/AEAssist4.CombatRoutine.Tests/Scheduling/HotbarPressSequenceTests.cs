using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Xunit;
using static AEAssist4.CombatRoutine.Tests.SchedulerScaffold;

namespace AEAssist4.CombatRoutine.Tests;

// 用游戏队列替身验证热栏连按的时间窗、归属和停止条件。
public sealed class HotbarPressSequenceTests
{
    private static readonly ActionQueueRead Empty = new(0, 0, 17);
    private static readonly ActionQueueRead Queued = new(123, 9, 17);

    [Fact]
    public void PressesAtTheQueueCadenceUntilTheGcdIsReady()
    {
        var sequence = new HotbarPressSequence();
        var pulses = new List<uint>();
        var actions = ActionPort(pulses, () => Queued);
        WithFrame(frame =>
        {
            sequence.Pulse(actions, Queued.ActionId, 1000);
            sequence.Track(Empty, Queued, Queued.ActionId, Queued.TargetObjectId, frame, State(1000, gcd: 450));

            sequence.Advance(actions, frame, State(1139, gcd: 311));
            Assert.Single(pulses);
            sequence.Advance(actions, frame, State(1140, gcd: 310));
            sequence.Advance(actions, frame, State(1280, gcd: 170));
            sequence.Advance(actions, frame, State(1420, gcd: 30));
            sequence.Advance(actions, frame, State(1450, gcd: 0));
            sequence.Advance(actions, frame, State(1560, gcd: 420));
        });

        Assert.Equal(new uint[] { 123, 123, 123, 123 }, pulses);
    }

    [Theory]
    [InlineData(0u, 0ul, (ushort)17)]
    [InlineData(321u, 9ul, (ushort)17)]
    [InlineData(123u, 8ul, (ushort)17)]
    [InlineData(123u, 9ul, (ushort)18)]
    public void AbandonsTheSequenceWhenTheGameQueueChanges(uint id, ulong targetId, ushort sequenceId)
    {
        var sequence = new HotbarPressSequence();
        var pulses = new List<uint>();
        var queue = new ActionQueueRead(id, targetId, sequenceId);
        var actions = ActionPort(pulses, () => queue);
        WithFrame(frame =>
        {
            sequence.Track(Empty, Queued, Queued.ActionId, Queued.TargetObjectId, frame, State(1000, gcd: 450));
            sequence.Advance(actions, frame, State(1140, gcd: 310));
            queue = Queued;
            sequence.Advance(actions, frame, State(1280, gcd: 170));
        });

        Assert.Empty(pulses);
    }

    [Fact]
    public void DoesNotAdoptAnExistingQueueOrAnActionThatAlreadyStarted()
    {
        var sequence = new HotbarPressSequence();
        var pulses = new List<uint>();
        var actions = ActionPort(pulses, () => Queued);
        WithFrame(frame =>
        {
            var state = State(1000, gcd: 450);
            sequence.Track(Queued, Queued, Queued.ActionId, Queued.TargetObjectId, frame, state);
            sequence.Track(Empty with { Sequence = 16 }, Queued, Queued.ActionId, Queued.TargetObjectId, frame, state);
            sequence.Advance(actions, frame, State(1140, gcd: 310));
        });

        Assert.Empty(pulses);
    }

    [Fact]
    public void CancelsOnCycleChangeAndOnReset()
    {
        var sequence = new HotbarPressSequence();
        var pulses = new List<uint>();
        var actions = ActionPort(pulses, () => Queued);
        WithFrame(frame =>
        {
            sequence.Track(Empty, Queued, Queued.ActionId, Queued.TargetObjectId, frame, State(1000, gcd: 450));
            sequence.Advance(actions, frame, State(1140, gcd: 310, cycle: 2));

            sequence.Track(Empty, Queued, Queued.ActionId, Queued.TargetObjectId, frame, State(2000, gcd: 450));
            sequence.Reset();
            sequence.Advance(actions, frame, State(2140, gcd: 310));
        });

        Assert.Empty(pulses);
    }

    private static IMemApiAction ActionPort(List<uint> pulses, Func<ActionQueueRead?> queue)
        => DispatchProxyStub.Create<IMemApiAction>((method, args) =>
        {
            if (method.Name == nameof(IMemApiAction.ReadActionQueue))
                return queue();
            if (method.Name == nameof(IMemApiAction.PulseHotbarAction))
                pulses.Add((uint)args![0]!);
            return null;
        });
}
