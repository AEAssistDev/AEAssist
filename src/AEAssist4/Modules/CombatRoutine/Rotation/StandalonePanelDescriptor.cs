namespace AEAssist4.CombatRoutine;

// ACR 独立工具面板的宿主侧元数据（只存纯值与字符串，不持有包 ALC 对象引用）。
public readonly record struct StandalonePanelDescriptor(
    // 面板稳定键（同一 rotation 内唯一）。
    string PanelKey,
    // 面板标题的 i18n key。
    string TitleKey,
    // 默认是否打开。
    bool DefaultOpen,
    // 默认是否以独立浮窗弹出。
    bool DefaultPoppedOut);
