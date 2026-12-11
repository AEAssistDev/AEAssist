using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.JobPack.Beastmaster;

namespace AEAssist.ACR.BeastmasterAI;

/// <summary>驯兽师面板声明：通过 <see cref="AcrStandardUiBuilder"/> 装配浮窗开关、兽笛/借用热键与更新日志。</summary>
internal static class BeastmasterSettings
{
    public const string AutoSummonBattlehorn = "auto-summon-battlehorn";
    public const string AutoCapture = "auto-capture";
    public const string UseFinalSting = "use-final-sting";
    public const string AutoBeastTech = "auto-beast-tech";
    public const string Potion = "potion";

    private const string HotkeyBattlehorn1 = "summon-battlehorn-1";
    private const string HotkeyBattlehorn2 = "summon-battlehorn-2";
    private const string HotkeyBattlehorn3 = "summon-battlehorn-3";
    private const string HotkeyBorrow = "borrow-instinct";

    public const string OverlayPaneControls = "controls";
    public const string OverlayPaneHotkeys = "hotkeys";

    /// <summary>驯兽师声明的完整 UI、热键、更新日志与浮层窗格。</summary>
    public static readonly RotationUi Ui = BuildUi();

    private static RotationUi BuildUi() =>
        new AcrStandardUiBuilder()
            .ConfigureControlsPane(OverlayPaneControls, "ai.bst.overlay.controls_title", defaultPerRow: 4)
            .ConfigureHotkeysPane(OverlayPaneHotkeys, "ai.bst.overlay.hotkeys_title", defaultPerRow: 4)
            .AddToggle(
                AutoSummonBattlehorn,
                "ai.bst.auto_summon", // 无同行魔兽时自动召唤一号兽笛
                "ai.bst.short.auto_summon", // 自动召唤
                defaultValue: true,
                sectionKey: "ai.bst.section.familiar", // 魔兽与召唤
                descriptionKey: "ai.bst.auto_summon_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoCapture,
                "ai.bst.auto_capture", // 低血量自动尝试捕获可捕获怪物
                "ai.bst.short.auto_capture", // 自动捕获
                defaultValue: false,
                sectionKey: "ai.bst.section.familiar", // 魔兽与召唤
                descriptionKey: "ai.bst.auto_capture_hint",
                includeInOverlay: true)
            .AddToggle(
                UseFinalSting,
                "ai.bst.final_sting", // 终战前自动释放最后一击收尾
                "ai.bst.short.final_sting", // 最后一击
                defaultValue: false,
                sectionKey: "ai.bst.section.combat", // 战斗控制
                descriptionKey: "ai.bst.final_sting_hint",
                includeInOverlay: true)
            .AddToggle(
                AutoBeastTech,
                "ai.bst.auto_beast_tech", // 自动施放借用获得的魔兽技
                "ai.bst.short.auto_beast_tech", // 魔兽技
                defaultValue: false,
                sectionKey: "ai.bst.section.combat", // 战斗控制
                descriptionKey: "ai.bst.auto_beast_tech_hint",
                includeInOverlay: true)
            .AddToggle(
                Potion,
                "ai.bst.potion", // 双数分钟爆发使用力量药
                "ai.bst.short.potion", // 爆发药
                defaultValue: false,
                sectionKey: "ai.bst.section.combat", // 战斗控制
                descriptionKey: "ai.bst.potion_hint",
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBattlehorn1,
                "ai.bst.hotkey.battlehorn_1", // 召唤一号兽笛
                new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandBattlehorn1),
                iconActionId: BeastmasterActions.Battlehorn1.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBattlehorn2,
                "ai.bst.hotkey.battlehorn_2", // 召唤二号兽笛
                new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandBattlehorn2),
                iconActionId: BeastmasterActions.Battlehorn2.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBattlehorn3,
                "ai.bst.hotkey.battlehorn_3", // 召唤三号兽笛
                new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandBattlehorn3),
                iconActionId: BeastmasterActions.Battlehorn3.CanonicalId,
                includeInOverlay: true)
            .AddHotkey(
                HotkeyBorrow,
                "ai.bst.hotkey.borrow", // 借用同行魔兽本能
                new HotkeyChord(VirtualKeys.VK_B, Control: true, Alt: true),
                new Binding(BindingKind.Command, BeastmasterCommands.CommandMitSelfBorrow),
                iconActionId: BeastmasterActions.Borrow.CanonicalId,
                includeInOverlay: true)
            .AddChangelog(
                "4.1.0",
                "2026-12-11",
                "ai.bst.changelog.4_1_0.title",
                "ai.bst.changelog.4_1_0.rotation",
                "ai.bst.changelog.4_1_0.debug")
            .Build();
}
