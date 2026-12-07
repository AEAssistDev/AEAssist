using Dalamud.Game.ClientState.Objects.Types;

namespace AEAssist4.Framework.MemApi;

// 目标侧"只有该环境才知道的原始事实"的窄口子。
//
// **它存在的理由**：`MemApiTarget` 的 17 个成员里只有 3 处读会撞墙（`CanUseActionOn` 与 `ShieldPercent`
// 读 FFXIVClientStructs 内存、`HasPositional` 读 Lumina 的 BNpcBase 表），其余 14 个——**包括全部身位几何**
// （`FrontPosition`/`BehindPosition`/`SidePosition`/`ClosestAttackPosition`/`FlankPosition`）——只依赖
// 服务接口与标量。为这 3 处开一个口子，整个适配器就能在模拟环境下跑真实实现，而那 14 个成员不必再有一份
// 平行的假实现（给几何方法返回常量，等于把"没算"伪装成了一个值）。
//
// **口子里只装原始事实，不装结论**：这里回答"这个 BaseId 是不是全方位"，不回答"这个目标有没有身位"——
// 后半句是 `MemApiTarget.HasPositional` 自己的判定，跑的是真实代码。把结论放进接口就等于把算法复制一份
// 到模拟侧，而"同一个结论两份实现"正是这套模拟要避免的东西。
//
// **为什么同样的事在 `IMemApiAction` 上不做**（记在这里免得下一个人重新推一遍）：它有二十多个
// FFXIVClientStructs 入口，且读的是 `RecastDetail*` 这类指针。抽成标量口子等于把最烫手、最跟着客户端版本
// 走的生产代码重写成另一种形状，而它的模拟侧本来就已经有（而且必须有）一份独立的复唱实现——开这个口子
// 不会消掉任何重复，只会多一层间接。
public interface ITargetFacts
{
    /// <summary>
    /// 能否对目标使用指定动作（真机上是 `ActionManager.CanUseActionOnTarget`）。
    /// 目标为 null 时报 <c>false</c>；模拟环境在没有声明过这条事实时报不可用，不猜一个值。
    /// </summary>
    bool CanUseActionOn(IGameObject? target, uint actionId);

    /// <summary>在可选探测中查询动作目标兼容性；未提供读数时返回 null。</summary>
    bool? TryCanUseActionOn(IGameObject target, uint actionId);

    /// <summary>
    /// 目标的护盾百分比（0 表示没有护盾；真机上读 `Character.CharacterData.ShieldValue`）。
    /// 非角色对象报 0；模拟环境从世界的实体记录读，读不到报 0。
    /// </summary>
    uint ShieldPercent(IGameObject? target);

    /// <summary>
    /// 该 BaseId 是否全方位（真机上是 BNpcBase 表的 `IsOmnidirectional` 列）。
    /// 查不到这一行时真机报 <c>false</c>（按"有身位"处理）；模拟环境在没有声明过这条事实时报不可用，不猜一个值。
    /// </summary>
    bool IsOmnidirectional(uint baseId);
}
