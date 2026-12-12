using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.CombatRoutine.Ui;

// 框架开关由调度服务读写，浮层布局只保存格子的摆放与显隐。
internal sealed record FrameworkCombatToggle(
    string Key,
    string LabelKey,
    string ShortLabelKey,
    string DescriptionKey,
    Func<ICombatRoutineService, bool> Read,
    Action<ICombatRoutineService, bool> Write)
{
    private const string KeyPrefix = "host.combat.";

    public static readonly FrameworkCombatToggle AutoMitigation = new(
        KeyPrefix + "auto-mitigation",
        "combat.auto_mitigation", // 自动减伤
        "combat.auto_mitigation_short", // 减伤
        "combat.auto_mitigation_hint", // 统一控制自动自保、护盾、团减与死刑减伤
        static combat => combat.IsAutoMitigationEnabled,
        static (combat, enabled) => combat.IsAutoMitigationEnabled = enabled);

    public static readonly FrameworkCombatToggle Burst = new(
        KeyPrefix + "burst",
        "combat.burst_enabled", // 启用爆发
        "combat.burst_enabled_short", // 爆发
        "combat.burst_enabled_hint", // 控制所有 ACR 的自动爆发和爆发药
        static combat => combat.IsBurstEnabled,
        static (combat, enabled) => combat.IsBurstEnabled = enabled);

    public static readonly FrameworkCombatToggle Aoe = new(
        KeyPrefix + "aoe",
        "combat.aoe_enabled", // 启用AoE
        "combat.aoe_enabled_short", // AoE
        "combat.aoe_enabled_hint", // 控制所有 ACR 的范围伤害技能与AoE目标推荐
        static combat => combat.IsAoeEnabled,
        static (combat, enabled) => combat.IsAoeEnabled = enabled);

    public static readonly FrameworkCombatToggle OutOfCombat = new(
        KeyPrefix + "out-of-combat",
        "combat.out_of_combat_enabled", // 脱战动作
        "combat.out_of_combat_enabled_short", // 脱战
        "combat.out_of_combat_enabled_hint", // 允许所有 ACR 在脱战且无倒计时时预铺/自动开怪；关闭时只有倒计时或进战才启动
        static combat => combat.IsOutOfCombatActionsEnabled,
        static (combat, enabled) => combat.IsOutOfCombatActionsEnabled = enabled);

    public static IReadOnlyList<FrameworkCombatToggle> All { get; } = [AutoMitigation, Burst, Aoe, OutOfCombat];

    public string OverlayKey(IReadOnlyList<UiControl> controls, IReadOnlyList<RotationHotkey> hotkeys)
    {
        // ACR 已经声明的同名键保有原来的身份及布局位置。
        var key = Key;
        while (controls.Any(control => control.Key == key) || hotkeys.Any(hotkey => hotkey.Key == key))
            key += "~";
        return key;
    }

    public static FrameworkCombatToggle? FindOverlayToggle(string key,
        IReadOnlyList<UiControl> controls, IReadOnlyList<RotationHotkey> hotkeys)
    {
        if (key.StartsWith(KeyPrefix, StringComparison.Ordinal))
            foreach (var toggle in All)
                if (key == toggle.OverlayKey(controls, hotkeys))
                    return toggle;
        return null;
    }
}
