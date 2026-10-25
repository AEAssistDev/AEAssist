using AEAssist4.Simulation;
using Dalamud.Game.ClientState.Objects.Enums;
using Dalamud.Game.ClientState.Objects.SubKinds;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;

namespace AEAssist4.Simulator.DalamudMock;

// IObjectTable 的模拟实现：世界里有几个实体，这里就能查到几个。
//
// 以前这里是**一张恒空的表**——本地玩家恒 null、`CreateObjectReference` 恒 null、所有枚举恒空。
// 而世界从阶段 0 起就持有实体表，于是"世界有实体"与"对象表里一个都没有"是同一批事实的两个答案，
// 而真实适配器要读的时候读到的永远是后者。现在两边同源：对象就是世界的视图（`WorldObjects`），
// 世界推进之后同一个 objectId 的读数跟着变，不需要任何同步步骤。
//
// **哪几类枚举有内容、哪几类还是空**（不留给下一个人猜）：
//   `PlayerObjects` = Pc 实体；`CharacterManagerObjects`/`ClientObjects` = 全部实体
//   （模拟环境里的对象都是本地客户端的）；`EventObjects`/`StandObjects`/`ReactionEventObjects`
//   = 空——世界不产生事件物体/家具/反应事件。要区分它们得让 `SimEntity` 声明自己的 `ObjectKind`，
//   今天没有这个需求（见 `WorldObjectReader` 的说明）。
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
