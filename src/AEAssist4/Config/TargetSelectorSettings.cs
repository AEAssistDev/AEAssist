namespace AEAssist4.Config;

// 目标选择器的插件级设置，可独立于战斗循环启用。
[Serializable]
public sealed class TargetSelectorSettings
{
    public const int MinRangeYalms = 1;
    public const int MaxRangeYalms = 50;

    private int _rangeYalms = 30;

    public bool Enabled { get; set; }
    public bool ExcludeTrainingDummies { get; set; }
    public bool KeepCurrentTarget { get; set; }
    public TargetSelectorPriority Priority { get; set; } = TargetSelectorPriority.Nearest;

    public int RangeYalms
    {
        get => _rangeYalms;
        set => _rangeYalms = Math.Clamp(value, MinRangeYalms, MaxRangeYalms);
    }
}
