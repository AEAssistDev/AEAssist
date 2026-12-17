namespace AEAssist4.Config;

// 副本技能自动化设置。开关按实际动作 ID 持久化，包括变化后的动作。
public sealed class DutyActionSettings
{
    public bool AutoUseOccultCrescentActions { get; set; } = true;
    public bool AutoUseVariantActions { get; set; } = true;
    public HashSet<uint> DisabledOccultCrescentActions { get; set; } = [];
    public HashSet<uint> DisabledVariantActions { get; set; } = [];
    public Dictionary<uint, Dictionary<PhantomActionOption, int>> OccultCrescentConditions { get; set; } = [];

    internal bool IsActionEnabled(uint id) => !DisabledOccultCrescentActions.Contains(id);
    internal bool IsVariantActionEnabled(uint settingsId) => !DisabledVariantActions.Contains(settingsId);
}
