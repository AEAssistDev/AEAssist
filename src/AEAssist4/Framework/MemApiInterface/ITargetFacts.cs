using Dalamud.Game.ClientState.Objects.Types;

namespace AEAssist4.Framework.MemApi;

// 目标原始事实接口：隔离仅环境可见的 3 项查询（CanUseActionOn / ShieldPercent / IsOmnidirectional），
// 使 MemApiTarget 其余 14 个身位与几何成员可在模拟环境复用真实实现。
// 只返回原始事实而不包含上层结论（如 HasPositional 仍由 MemApiTarget 自行计算）。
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
