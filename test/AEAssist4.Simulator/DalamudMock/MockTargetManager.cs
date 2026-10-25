using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// ITargetManager 的模拟实现：目标槽位由世界供给，写回世界。
//
// 七个槽位里只有三个世界里真有这条事实（当前目标/焦点目标/鼠标指向），它们读写都落在世界上，
// 于是界面上的目标切换在帧里也看得见。其余四个（上一个目标、软目标、GPose 目标、名牌鼠标指向）
// 世界没有对应字段——**读报 null，写明确抛**：静默吞掉一次写会让调用方以为切换成功了，
// 那比不支持更坏。要支持就先给世界加一个字段（那是加一条事实，不是加一个替身）。
public class MockTargetManager(SimulatedCombatWorld world) : ITargetManager
{
    public IGameObject? Target
    {
        get => Create(world.CurrentTargetObjectId);
        set => world.SetCurrentTarget(value?.GameObjectId);
    }

    public IGameObject? FocusTarget
    {
        get => Create(world.FocusTargetObjectId);
        set => world.SetFocusTarget(value?.GameObjectId);
    }

    public IGameObject? MouseOverTarget
    {
        get => Create(world.MouseOverTargetObjectId);
        set => world.SetMouseOverTarget(value?.GameObjectId);
    }

    public IGameObject? PreviousTarget
    {
        get => null;
        set => throw NotSupported(nameof(PreviousTarget));
    }

    public IGameObject? SoftTarget
    {
        get => null;
        set => throw NotSupported(nameof(SoftTarget));
    }

    public IGameObject? GPoseTarget
    {
        get => null;
        set => throw NotSupported(nameof(GPoseTarget));
    }

    public IGameObject? MouseOverNameplateTarget
    {
        get => null;
        set => throw NotSupported(nameof(MouseOverNameplateTarget));
    }

    private IGameObject? Create(ulong? objectId) => objectId is { } id ? WorldObjects.Create(world, id) : null;

    private static NotSupportedException NotSupported(string slot) => new(
        $"模拟战斗世界没有 {slot} 这条事实，写它进不去。要支持先给 SimulatedCombatWorld 加一个字段。");
}
