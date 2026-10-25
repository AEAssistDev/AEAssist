using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;

namespace AEAssist4.Framework.MemApi;

// 战斗/区域状态 MemApi 适配器。
[Service(typeof(IMemApiAura))]
internal sealed class MemApiAura : IMemApiAura
{
    private readonly ICondition _condition;

    public MemApiAura(ICondition condition)
    {
        _condition = condition;
    }

    public bool IsInCombat() =>
        _condition[ConditionFlag.InCombat];

    public bool IsBetweenAreas() =>
        _condition[ConditionFlag.BetweenAreas];

    // 这些状态里游戏不接受动作请求，或者会接受请求之后再做一件我们不想要的事（骑乘时用动作**会下坐骑**）。
    // 口径来自旧框架 `SpellHelper.IsPlayerOccupied`：逐项对过，`IsTargetable` 除外（它不是 condition flag，
    // 而且 `MemApiCombat.IsTargetable` 已经单独回答这个事实）。
    //
    // 两个"读图"变体都认：`BetweenAreas` 是宿主单独报的那一位（`IsBetweenAreas()`），
    // `BetweenAreas51` 是同一个语义的另一个 flag id——旧框架两个都查，这里照旧，两个都漏掉任何一个是同一类事故。
    public bool IsPlayerOccupied() =>
        _condition[ConditionFlag.OccupiedInQuestEvent]
        || _condition[ConditionFlag.OccupiedInCutSceneEvent]
        || _condition[ConditionFlag.Occupied33]
        || _condition[ConditionFlag.Occupied38]
        || _condition[ConditionFlag.Mounted]
        || _condition[ConditionFlag.RolePlaying]
        || _condition[ConditionFlag.InFlight]
        || _condition[ConditionFlag.Diving]
        || _condition[ConditionFlag.Swimming]
        || _condition[ConditionFlag.Unconscious]
        || _condition[ConditionFlag.InThisState89]
        || _condition[ConditionFlag.MeldingMateria]
        || _condition[ConditionFlag.BetweenAreas51];
}
