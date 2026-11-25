using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;

namespace AEAssist.ACR.WarriorAI;

/// <summary>保留对爆发、减伤以及可能改变站位或仇恨的动作的控制。</summary>
internal static class WarriorSettings
{
    public const string Aoe = "aoe";
    public const string Burst = "burst";
    public const string Defense = "defense";
    public const string Defiance = "defiance";
    public const string GapCloser = "gap-closer";
    public const string Holmgang = "holmgang";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    private const string ShirkOtherTank = "shirk-other-tank";

    public static readonly RotationUi Ui = new(
        Controls:
        [
            new(Aoe, "ai.war.aoe", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动选择范围循环
            new(Burst, "ai.war.burst", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动狂暴／原初的解放
            new(Defense, "ai.war.defense", UiControlKind.Toggle, SettingValue.FromBool(true)), // 自动自保与团队减伤
            new(Defiance, "ai.war.defiance", UiControlKind.Toggle, SettingValue.FromBool(false)), // 战斗中自动开启守护
            new(GapCloser, "ai.war.gap_closer", UiControlKind.Toggle, SettingValue.FromBool(false)), // 允许突进到远处目标
            new(Holmgang, "ai.war.holmgang", UiControlKind.Toggle, SettingValue.FromBool(false)), // 危急时自动死斗
            new(CountdownPull, "ai.war.countdown_pull", UiControlKind.Toggle, SettingValue.FromBool(false)), // 倒计时飞斧开怪
            new(Potion, "ai.war.potion", UiControlKind.Toggle, SettingValue.FromBool(false)) // 双数分钟爆发使用力量药
        ],
        Settings: [],
        Hotkeys:
        [
            new(ShirkOtherTank, "ai.war.hotkey.shirk_other_tank", // 退避给另一名坦克
                new HotkeyChord(VirtualKeys.VK_T, Control: true, Alt: true),
                new Binding(BindingKind.Command, nameof(WarriorCommands.ShirkOtherTank)))
            {
                IconActionId = WarriorActions.Shirk.CanonicalId,
            },
        ])
    {
        Panes =
        [
            new("hotkeys", "ai.war.overlay.hotkeys_title", OverlayPaneKind.Hotkeys, [ShirkOtherTank]) // AI 热键
        ],
    };
}
