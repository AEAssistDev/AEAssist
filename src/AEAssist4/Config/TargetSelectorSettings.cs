namespace AEAssist4.Config;

// 目标选择器的插件级设置，可独立于战斗循环启用。
[Serializable]
public sealed class TargetSelectorSettings
{
    // 控制自动切换或清除硬目标。
    public bool Enabled { get; set; }
    public bool DisableOnDeath { get; set; }
    public bool PrioritizeAttackMarkers { get; set; }
    public bool ExcludeIgnoreMarkedTargets { get; set; }
    public bool ExcludeTrainingDummies { get; set; }
    public bool KeepCurrentTarget { get; set; }
    public TargetSelectorPriority Priority { get; set; } = TargetSelectorPriority.Nearest;
    // 自定义条件规则：独立设置条件与权重，与时间轴 targetRules 同时生效。
    public List<TargetSelectorRule> CustomRules { get; set; } = [];
}
