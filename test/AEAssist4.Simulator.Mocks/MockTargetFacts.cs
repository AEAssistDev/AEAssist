using AEAssist4.Framework.MemApi;
using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Objects.Types;

namespace AEAssist4.Simulator.DalamudMock;

// `ITargetFacts` 在模拟环境下的实现：三个事实里的一个从世界实体读，两个由场景声明。
//
// 它替掉的是 `MockMemApiTarget` 那份平行实现：整个 `IMemApiTarget` 被换掉时，身位几何返回常量，
// 把"没算"伪装成了一个值。现在只有这三处读取被环境接走，`MemApiTarget` 的其余 14 个成员——包括全部身位
// 几何——跑的是真实代码。
//
// 没声明过的就报"读不到"，不猜一个值：`CanUseActionOn` 与 `IsOmnidirectional` 在真机上读的是内存与
// 数据表，世界没有从别处推出来的办法（见 `SimulatedCombatWorld` 的那两组声明）。猜 `true` 会让
// "这个技能打不到那个目标"的分支永远走不到；猜 `false` 会让能打的技能被打不出来。两种都比抛更坏——
// 抛出来一眼就能看出"这个场景没声明"，而猜出来的值要人肉比对才发现。
public sealed class MockTargetFacts(SimulatedCombatWorld world) : ITargetFacts
{
    public bool CanUseActionOn(IGameObject? target, uint actionId)
    {
        if (target == null)
            return false;

        return TryCanUseActionOn(target, actionId)
            ?? throw new NotSupportedException(
                $"场景没有声明过“能不能对目标 {target.GameObjectId} 用动作 {actionId}”。"
                + "用 world.DeclareActionUsableOnTarget(...) 声明它——口子不猜值。");
    }

    public bool? TryCanUseActionOn(IGameObject target, uint actionId)
    {
        if (world.TryReadActionUsableOnTarget(target.GameObjectId, actionId, out var usable))
            return usable;

        // 普通模拟场景的快照已声明敌对性。需要测试特殊目标时可显式覆盖这条技能读数。
        return actionId == MemApiTarget.HostileTargetProbeActionId && world.TryGetEntity(target.GameObjectId, out var entity)
            ? entity.Snapshot.IsHostile : null;
    }

    // 护盾值是世界里真有的那条事实（`EntitySnapshot.ShieldPercent`），如实读；读不到（没这个对象）报 0。
    public uint ShieldPercent(IGameObject? target) =>
        target != null && WorldObjectReader.TryRead(world, target.GameObjectId, out var facts)
            ? facts.ShieldPercent
            : 0;

    public bool IsOmnidirectional(uint baseId) =>
        world.TryReadOmnidirectional(baseId, out var omnidirectional)
            ? omnidirectional
            : throw new NotSupportedException(
                $"场景没有声明过“BaseId {baseId} 是不是全方位”。用 world.DeclareOmnidirectional(...) 声明它——口子不猜值。");
}
