using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;

namespace AEAssist4.Framework.Automation;

// 特殊迷宫探索（V&C Dungeon）的多变技能。同一技能在不同等级/版本下有多个动作 ID，
// 归到同一个设置项；提交与确认仍使用槽位里当前实际的动作 ID。
internal enum VariantActionKind : byte
{
    Cure,
    Raise,
    RaiseIi,
    Rampart,
    Ultimatum,
    SpiritDart,
    EagleEyeShot
}

internal readonly record struct VariantActionInfo(uint ActionId, uint SettingsId, VariantActionKind Kind, bool IsGcd,
    long MinimumIntervalMs = 0)
{
    public ActionCatalogKey Key { get; } = new($"{DutyActionAutomation.KeyPrefix}{ActionId}");
    public bool TargetsDead => Kind is VariantActionKind.Raise or VariantActionKind.RaiseIi;
}

// 多变技能目录。UiActions 是自动化页展示的一行，Actions 是槽位可能返回的全部版本。
internal static class VariantActionCatalog
{
    public static readonly VariantActionInfo[] UiActions =
    [
        new(29729, 29729, VariantActionKind.Cure, IsGcd: true),
        new(29731, 29731, VariantActionKind.Raise, IsGcd: true),
        new(29734, 29734, VariantActionKind.RaiseIi, IsGcd: true),
        new(29733, 29733, VariantActionKind.Rampart, IsGcd: false, MinimumIntervalMs: 55_000),
        new(29730, 29730, VariantActionKind.Ultimatum, IsGcd: false),
        new(29732, 29732, VariantActionKind.SpiritDart, IsGcd: false, MinimumIntervalMs: 29_000),
        new(46942, 46942, VariantActionKind.EagleEyeShot, IsGcd: false),
    ];

    private static readonly VariantActionInfo[] AllActions =
    [
        new(29729, 29729, VariantActionKind.Cure, IsGcd: true),
        new(33862, 29729, VariantActionKind.Cure, IsGcd: true),
        new(46939, 29729, VariantActionKind.Cure, IsGcd: true),
        new(29731, 29731, VariantActionKind.Raise, IsGcd: true),
        new(29734, 29734, VariantActionKind.RaiseIi, IsGcd: true),
        new(29733, 29733, VariantActionKind.Rampart, IsGcd: false, MinimumIntervalMs: 55_000),
        new(33864, 29733, VariantActionKind.Rampart, IsGcd: false, MinimumIntervalMs: 55_000),
        new(46941, 29733, VariantActionKind.Rampart, IsGcd: false, MinimumIntervalMs: 55_000),
        new(29730, 29730, VariantActionKind.Ultimatum, IsGcd: false),
        new(29732, 29732, VariantActionKind.SpiritDart, IsGcd: false, MinimumIntervalMs: 29_000),
        new(33863, 29732, VariantActionKind.SpiritDart, IsGcd: false, MinimumIntervalMs: 29_000),
        new(46940, 29732, VariantActionKind.SpiritDart, IsGcd: false, MinimumIntervalMs: 29_000),
        new(46942, 46942, VariantActionKind.EagleEyeShot, IsGcd: false),
    ];

    private static readonly Dictionary<uint, VariantActionInfo> ByActionId = BuildByActionId();

    public static bool TryGet(uint actionId, out VariantActionInfo info) => ByActionId.TryGetValue(actionId, out info);

    private static Dictionary<uint, VariantActionInfo> BuildByActionId()
    {
        var result = new Dictionary<uint, VariantActionInfo>(AllActions.Length);
        foreach (var action in AllActions)
            result[action.ActionId] = action;
        return result;
    }
}
