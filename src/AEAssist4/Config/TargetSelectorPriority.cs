namespace AEAssist4.Config;

// 通用选敌优先级；数值随插件配置持久化。
public enum TargetSelectorPriority
{
    Nearest = 0,
    HighestMaxHp = 1,
    LowestMaxHp = 2,
    HighestCurrentHp = 3,
    LowestCurrentHp = 4
}
