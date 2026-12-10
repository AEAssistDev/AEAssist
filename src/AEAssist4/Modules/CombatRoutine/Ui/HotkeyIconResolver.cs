using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Framework.MemApi;
using Dalamud.Bindings.ImGui;

namespace AEAssist4.CombatRoutine.Ui;

// 热键图标的解析顺序，只此一份：面板热键页与战斗浮层都从这里取图。
//
// 抽出来的理由是"两处各写一遍必然写歪一次"：这条顺序（作者声明的文件 → 图标 id → 动作 id →
// 绑定反查的动作）是契约的一部分（`openspec/specs/combat-routine-hotkeys/spec.md` 与
// `docs/combat-routine-package-authoring.md` 的图标一节），而它在界面上出错时**不报错**——
// 只是某个热键没有图标、退回文本，没有任何日志。
//
// 图标只是展示层：取不到就返回 null，调用点画文本，派发行为一点不变。
internal static class HotkeyIconResolver
{
    // 一个热键指向的动作 id：用于查技能图标，也用于图标皮肤上的冷却与充能。
    //
    // 作者显式声明的 `IconActionId` 优先——绑 `Mutation` / `Command` 的热键没有 `PriorityRequest`
    // 可反查，而作者清楚这条热键说的是哪个技能。0 是"没有单一动作"的诚实答案，不是错误。
    //
    // 参数是拆开的两样而不是 `RotationHotkey`：浮层手上只有从声明里抄下来的那份投影
    // （`OverlayItem`），拼一个只为传参的假热键会让"哪几个字段真的参与了判定"变得看不出来。
    internal static uint ActionIdFor(RotationUi definition, ActionCatalog catalog, uint iconActionId, Binding? binding)
        => iconActionId > 0
            ? iconActionId
            : binding is { Kind: BindingKind.PriorityRequest } request ? CanonicalIdFor(definition, catalog, request) : 0;

    // 图标纹理。顺序：`IconFile` → `IconId` → 动作 id 对应的游戏技能图标。
    // 返回的共享纹理句柄只在当前绘制帧有效；调用点每次绘制重新解析，不缓存结果。
    internal static ImTextureID? Resolve(IMemApiIcon icons, string? iconFile, uint iconId, uint actionId)
    {
        if (!string.IsNullOrEmpty(iconFile))
        {
            // 声明阶段已经拒绝绝对路径与 `..`（`RotationUiSchema.InvalidIconFile`），这里只管拼接。
            var resourcesDir = string.IsNullOrEmpty(App.ResourcesDirectory)
                ? Path.Combine(App.BaseDirectory, "Resources")
                : App.ResourcesDirectory;
            var path = Path.Combine(resourcesDir, iconFile);
            if (icons.TryGetTexture(path, out var fileTexture) && fileTexture is not null)
                return fileTexture.Handle;
        }

        if (iconId > 0 && icons.GetIconTexture((int)iconId, out var iconTexture) && iconTexture is not null)
            return iconTexture.Handle;

        if (actionId > 0 && icons.GetActionTexture(actionId, out var actionTexture) && actionTexture is not null)
            return actionTexture.Handle;

        return null;
    }

    // `PriorityRequest` 的 SourceKey → 模板 → 动作键 → 目录里的规范 id。任何一跳落空就返回 0。
    //
    // `internal` 是为了让这条"技能 id → 图标"的判据能在无头进程里直接断言：走 `Resolve` 的话
    // 要一份真纹理服务，而这条规则本身与渲染无关。
    internal static uint CanonicalIdFor(RotationUi definition, ActionCatalog catalog, Binding binding)
    {
        if (binding.Kind != BindingKind.PriorityRequest)
            return 0;

        var templates = definition.PriorityRequests;
        for (var index = 0; index < templates.Count; index++)
        {
            if (!string.Equals(templates[index].SourceKey, binding.Name, StringComparison.Ordinal))
                continue;
            var actionKey = templates[index].ActionKey;
            var entries = catalog.Entries;
            for (var entryIndex = 0; entryIndex < entries.Count; entryIndex++)
                if (entries[entryIndex].Key.Equals(actionKey))
                    return entries[entryIndex].CanonicalId;
            return 0;
        }
        return 0;
    }
}
