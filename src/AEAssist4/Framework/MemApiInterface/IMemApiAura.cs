namespace AEAssist4.Framework.MemApi;

// 战斗/区域状态 MemApi 接口。
//
// 这里原先是一整批 aura 查询（HasAura / HasAnyAura / GetAuraTimeLeft / GetAuraStack / IsPotted /
// HasDispellableDebuff ...）。它们是**功能重复**，不是"暂时没人用"：帧的 `StatusSnapshot` 一次性
// 给出 StatusId / SourceObjectId / RemainingMs / Stacks / CanDispel，FrameQuery 又在上面提供了
// HasOwnedStatus / OwnedStatusRemaining / HasDispellableDebuff，查询者拿不到 IBattleChara 也能问同样的事。
// 而且帧快照源本来就是自己遍历 `character.StatusList` 填帧的（MemApiCombatFrameSnapshotSource.cs），
// 没走这里——留着就是同一批事实的第二条路。删除理由与帧侧对应物记在 MemApiInterface/AGENTS.md。
//
// 剩下这两个是"整场状态"类读数，跟 aura 无关。名字是先于这次清理存在的，暂时不动。
//
// 第三个成员 `IsPlayerOccupied` 是 2026-10-18 加的：执行门以前只看"死了没有 / 在不在读图"，
// 于是骑乘、飞行、过场、任务事件、镶嵌这些东西里照样每帧提交动作。旧框架 `SpellHelper.IsPlayerOccupied`
// 管着 14 项，这里逐项对过（`IsTargetable` 除外——它不是 condition flag，`MemApiCombat.IsTargetable` 已有）。
public interface IMemApiAura
{
    /// <summary>是否处于战斗状态</summary>
    bool IsInCombat();
    /// <summary>是否处于区域过渡 (读图) 状态</summary>
    bool IsBetweenAreas();
    /// <summary>
    /// 玩家是否被游戏状态占住、此刻不该提交动作（骑乘 / 过场 / 任务事件 / 潜水 / 游泳 / 镶嵌 …）。
    /// <para>与 <see cref="IsBetweenAreas"/> 分开：读图是宿主单独报的一位事实（`ACR state:` 那行里它自己一位），
    /// 这个方法覆盖的是其余那些"游戏不会执行我们请求的动作、甚至会把我们带到一个不想要的状态里去"的情形
    /// ——骑乘时用动作**会下坐骑**。</para>
    /// </summary>
    bool IsPlayerOccupied();
}
