using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// `IObjectTable` 模拟实现：直接返回世界的 `WorldObjects` 视图，保证对象表与模拟世界同源。
// `PlayerObjects` 返回 `Pc` 实体，`CharacterManagerObjects`/`ClientObjects` 返回全部实体，`EventObjects`/`StandObjects`/`ReactionEventObjects` 为空。
public class MockObjectTable(SimulatedCombatWorld world) : IObjectTable
{
    public nint Address => nint.Zero;
    public int Length => world.Entities.Length;

    public IPlayerCharacter? LocalPlayer => WorldObjects.Create(world, world.Player.ObjectId) as IPlayerCharacter;

    public IEnumerable<IBattleChara> PlayerObjects => All().OfType<IBattleChara>().Where(o => o.ObjectKind == ObjectKind.Pc);
    public IEnumerable<IGameObject> CharacterManagerObjects => All();
    public IEnumerable<IGameObject> ClientObjects => All();
    public IEnumerable<IGameObject> EventObjects => [];
    public IEnumerable<IGameObject> StandObjects => [];
    public IEnumerable<IGameObject> ReactionEventObjects => [];

    public IGameObject? this[int index] => index >= 0 && index < Length
        ? WorldObjects.Create(world, world.Entities[index].Snapshot.ObjectId)
        : null;

    // 这个仓里 ObjectId 与 EntityId 是同一个游戏实体 id（见 `SimEntity` 的说明），所以两个查找是同一件事。
    public IGameObject? SearchById(ulong gameObjectId) => WorldObjects.Create(world, gameObjectId);
    public IGameObject? SearchByEntityId(uint entityId) => WorldObjects.Create(world, entityId);

    public nint GetObjectAddress(int index) => nint.Zero;
    // 从裸地址造对象引用要有游戏内存；模拟环境没有，如实报 null。
    public IGameObject? CreateObjectReference(nint address) => null;

    public IEnumerator<IGameObject> GetEnumerator() => All().GetEnumerator();
    System.Collections.IEnumerator System.Collections.IEnumerable.GetEnumerator() => GetEnumerator();

    // 不走迭代器：`world.Entities` 是 `ReadOnlySpan`，它不能被 yield 跨过边界（CS4007）。
    // 这条路径不在零分配的回填路径上（帧来源是世界，不是对象表），所以照常建集合。
    private List<IGameObject> All()
    {
        var all = new List<IGameObject>(world.Entities.Length);
        foreach (var entity in world.Entities)
        {
            if (WorldObjects.Create(world, entity.Snapshot.ObjectId) is { } gameObject)
                all.Add(gameObject);
        }

        return all;
    }
}
