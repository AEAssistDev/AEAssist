using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist.ACR.MachinistAI;

/// <summary>机工士面板控制爆发能力技、野火适用目标、自动群攻和炮塔／人偶的召唤电能。</summary>
internal static class MachinistSettings
{
    public const string Burst = "burst";
    public const string WildfireBossOnly = "wildfire-boss-only";
    public const string Aoe = "aoe";
    public const string RobotBattery = "robot-battery";
    public const string AutomaticRobotBattery = "auto";

    public static readonly RotationUi Ui = new(
        Controls: [new(Burst, "ai.mch.burst", UiControlKind.Toggle, SettingValue.FromBool(true)) // 启用爆发
        {
            DescriptionKey = "ai.mch.burst_hint", // 暂缓野火、枪管加热和整备
        }, new(Aoe, "ai.mch.aoe", UiControlKind.Toggle, SettingValue.FromBool(true)) // 启用群攻
        {
            DescriptionKey = "ai.mch.aoe_hint", // 命中至少三个目标时自动使用群攻战技
        }, new(RobotBattery, "ai.mch.robot_battery", UiControlKind.Select, // 召唤电能
            SettingValue.FromOptionKey(AutomaticRobotBattery),
            Options:
            [
                new(AutomaticRobotBattery, "ai.mch.robot_battery_auto"), // 自动（爆发与防溢出）
                new("50", "ai.mch.robot_battery_50"), // 50
                new("60", "ai.mch.robot_battery_60"), // 60
                new("70", "ai.mch.robot_battery_70"), // 70
                new("80", "ai.mch.robot_battery_80"), // 80
                new("90", "ai.mch.robot_battery_90"), // 90
                new("100", "ai.mch.robot_battery_100"), // 100
            ])
        {
            DescriptionKey = "ai.mch.robot_battery_hint", // 固定档位达到设定电能后召唤炮塔或人偶
        }],
        Settings: [new(WildfireBossOnly, "ai.mch.wildfire_boss_only", UiControlKind.Toggle, SettingValue.FromBool(false)) // 野火仅用于 Boss
        {
            DescriptionKey = "ai.mch.wildfire_boss_only_hint", // 仅在当前目标被识别为 Boss 时自动使用野火。训练假人也视为 Boss
        }],
        Hotkeys: [],
        Mutations: []);
}
