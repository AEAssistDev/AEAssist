using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Warrior;

namespace AEAssist.ACR.WarriorAI;

/// <summary>声明战士的守护、开怪、爆发药和退避热键设置。</summary>
internal static class WarriorSettings
{
    public const string Defiance = "defiance";
    public const string AutoPull = "auto-pull";
    public const string CountdownPull = "countdown-pull";
    public const string Potion = "potion";
    private const string ShirkOtherTank = "shirk-other-tank";

    public static readonly RotationUi Ui = new(
        Controls:
        [
            new(Defiance, "ai.war.defiance", UiControlKind.Toggle, SettingValue.FromBool(false)), // 战斗中自动开启守护
            new(AutoPull, "ai.war.auto_pull", UiControlKind.Toggle, SettingValue.FromBool(false)), // 自动拉怪并维持一仇（迷宫）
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
