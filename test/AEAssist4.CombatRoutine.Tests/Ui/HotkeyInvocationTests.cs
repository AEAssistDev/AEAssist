using AEAssist4.CombatRoutine.Contracts;
using Xunit;

namespace AEAssist4.CombatRoutine.Tests;

// 时间轴拉起热键这条路上的契约：空 key 在校验期被拒；命中后进待派发队列。
// 真正的"绕过热键自身的 Conditions/enabled"发生在宿主侧——CombatRoutineService.RunFrame 按 key
// 查出已声明的 RotationHotkey，经 IBindingDispatcher 派发，从不走 hotkeys.Process。
public sealed class HotkeyInvocationTests
{
    private readonly HeadlessCombatHarness _harness = new();

    [Fact]
    public void PublishRejectsEmptyHotkeyKey()
    {
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();
        var root = new TimelineActionNode([new HotkeyInvocationAction("")]);
        Assert.Equal(TimelineRejectionReason.InvalidValue, interpreter.Publish(new TimelinePublication(owner, root, []), owner));
    }

    [Fact]
    public void HotkeyInvocationActionIsQueuedForDispatch()
    {
        var timeline = Loaded(new TimelineActionNode([new HotkeyInvocationAction("hotkey.test")]));

        Assert.Contains(Frame(timeline), action => action is HotkeyInvocationAction hotkey && hotkey.HotkeyKey == "hotkey.test");
    }

    [Fact]
    public void AllActionsInABatchAreQueuedTogether()
    {
        var timeline = Loaded(new TimelineActionNode(
        [
            new SettingMutationAction("burst.on"),
            new SettingMutationAction("songs.on"),
            new NamedCommandInvocationAction("cmd"),
            new HotkeyInvocationAction("hotkey.opener")
        ]));

        var dispatched = Frame(timeline);
        Assert.Equal(4, dispatched.Count);
        Assert.Equal(2, dispatched.Count(action => action is SettingMutationAction));
        Assert.Single(dispatched, action => action is NamedCommandInvocationAction);
        Assert.Single(dispatched, action => action is HotkeyInvocationAction);
    }

    private TimelineInterpreter Loaded(TimelineNode root)
    {
        var owner = PackageSessionKey.Create("timeline");
        var interpreter = new TimelineInterpreter();
        Assert.Equal(TimelineRejectionReason.None, interpreter.Publish(new TimelinePublication(owner, root, []), owner));
        return interpreter;
    }

    private IReadOnlyList<TimelineTriggerAction> Frame(TimelineInterpreter interpreter)
    {
        _harness.Encounter = new EncounterSnapshot(true, 10_000, null, 1, 1, DutyState.InProgress, 1, false, true, false, 100);
        IReadOnlyList<TimelineTriggerAction> dispatched = [];
        Assert.True(_harness.Publish(frame =>
        {
            interpreter.Tick(frame);
            dispatched = interpreter.DrainDispatched().ToArray();
        }));
        return dispatched;
    }
}
