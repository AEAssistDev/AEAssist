namespace AEAssist4.Config;

// 模块显示顺序集中常量。越小越靠前。新增模块在此声明。
// 归 Config/ —— 与 UpdatePriorities 同属"需集中定义、人看人改"的配置。
public static class ModuleOrder
{
    public const int Home = 0;
    public const int CombatRoutine = 100;
    // public const int Gathering = 200;
    // public const int Crafting = 300;
    // public const int Settings = 999;
}
