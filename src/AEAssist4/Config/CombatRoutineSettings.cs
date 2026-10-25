namespace AEAssist4.Config;

// CombatRoutine 模块的持久化配置：开关、选中 ACR、最近重载目录与白名单。
[Serializable]
public sealed class CombatRoutineSettings
{
    public bool IsEnabled { get; set; }
    public string SelectedRotationKey { get; set; } = string.Empty;
    public string LastReloadFolder { get; set; } = string.Empty;
    public bool AuthoringDiagnosticsExpanded { get; set; } = true;
    // 详细日志：打开就把 CoreLogger 的最低级别降到 Debug。存在的理由是 Release 构建默认不收 Debug，
    // 而"把日志交回来排查"这件事不该要求用户专门去编一个 Debug 包。
    public bool VerboseLog { get; set; }
    // 宿主插槽策略：允许常规决策占第三插（plan 里明确声明要第三插的步骤不受这个开关限制）。
    public bool AllowTripleWeave { get; set; }
    // 战斗浮层的显隐/锁定/穿透/透明度**不在这里**了：它们是 per-ACR 的布局，存在第五个
    // `AtomicJsonStore`（`overlay-layout.json`，见 `Framework/Windows/OverlayLayout.cs`）。
    // 旧版的四个字段（`OverlayVisible` / `OverlayLocked` / `OverlayClickthrough` / `OverlayBgAlpha`）
    // 已删除，旧值不迁移；升级后需要重新调浮层。
    // 用户为每种主属性选定的爆发药物品 id（0 或缺失表示还没选）。这是全局偏好，与具体 ACR 无关；
    // 具体职业该看哪一项由 PotionItemResolver 的职业表决定，作者侧不参与。
    public Dictionary<PotionStat, uint> PotionChoices { get; set; } = new();
}
