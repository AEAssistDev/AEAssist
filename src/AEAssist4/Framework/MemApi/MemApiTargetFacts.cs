using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Objects.Types;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Character;
using FFXIVClientStructs.FFXIV.Client.Game.Object;
using Lumina.Excel.Sheets;

namespace AEAssist4.Framework.MemApi;

// `ITargetFacts` 的线上实现：把三处游戏读取原样搬过来。
//
// 这三段以前内联在 `MemApiTarget` 里（`CanUseActionOn`/`HasPositional`/`ShieldPercent`），行为一字不改——
// 搬动只是为了让它们成为"一个环境可以替换的一层"，判定与几何仍然留在 `MemApiTarget` 里跑真实代码。
[Service(typeof(ITargetFacts))]
internal sealed class MemApiTargetFacts : ITargetFacts
{
    private readonly IDataManager _dataManager;

    public MemApiTargetFacts(IDataManager dataManager)
    {
        _dataManager = dataManager;
    }

    public unsafe bool CanUseActionOn(IGameObject? target, uint actionId)
    {
        if (target == null) return false;
        return ActionManager.CanUseActionOnTarget(actionId, (GameObject*)target.Address);
    }

    public unsafe uint ShieldPercent(IGameObject? target)
    {
        if (target is not ICharacter ch) return 0;
        var ptr = (Character*)ch.Address;
        return ptr != null ? ptr->CharacterData.ShieldValue : 0u;
    }

    // `HasPositional` 原先写的是 `row is not { IsOmnidirectional: true }`，也就是"查不到行 → 有身位"。
    // 这里给的是那个**列的原始值**，取反留在适配器里：查不到行意味着 `IsOmnidirectional` 为 false，
    // 于是适配器算出来的结论与搬动之前逐字一致。
    public bool IsOmnidirectional(uint baseId) =>
        _dataManager.GetExcelSheet<BNpcBase>()?.GetRow(baseId) is { IsOmnidirectional: true };
}
