using AEAssist4.ACR.Common;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.Jobs.BlackMage;
using AEAssist4.Jobs.Monk;
using AEAssist4.Jobs.Paladin;

namespace AEAssist.ACR.BaseClassAI;

internal enum BaseClassUiKind
{
    Tank,
    Healer,
    Melee,
    Caster,
    Ranged,
}

/// <summary>基础职业的轻量作者界面：只暴露实际使用的开关与 30 级前可用热键。</summary>
internal static class BaseClassUi
{
    public static RotationUi Build(string rotationId, BaseClassUiKind kind)
    {
        var builder = new AcrStandardUiBuilder();
        var controlKeys = new List<string>();
        var hotkeyKeys = new List<string>();

        switch (kind)
        {
            case BaseClassUiKind.Tank:
                builder.AddToggle(
                    BaseClassActions.AutoPullKey,
                    "ai.bc.auto_pull",
                    "ai.bc.auto_pull_short",
                    defaultValue: true,
                    sectionKey: "ai.bc.section.controls",
                    descriptionKey: "ai.bc.auto_pull_hint",
                    includeInOverlay: true);
                controlKeys.Add(BaseClassActions.AutoPullKey);
                AddHotkey(builder, hotkeyKeys, "reprisal", "ai.bc.hotkey.reprisal",
                    new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                    BaseClassCommands.CommandReprisal, PaladinActions.Reprisal.CanonicalId);
                AddHotkey(builder, hotkeyKeys, "rampart", "ai.bc.hotkey.rampart",
                    new HotkeyChord(VirtualKeys.VK_2, Control: true, Alt: true),
                    BaseClassCommands.CommandRampart, PaladinActions.Rampart.CanonicalId);
                AddHotkey(builder, hotkeyKeys, "interrupt", "ai.bc.hotkey.interrupt",
                    new HotkeyChord(VirtualKeys.VK_3, Control: true, Alt: true),
                    BaseClassCommands.CommandInterrupt, PaladinActions.Interject.CanonicalId);
                break;

            case BaseClassUiKind.Healer:
                builder.AddToggle(
                    BaseClassActions.AutoHealKey,
                    "ai.bc.auto_heal",
                    "ai.bc.auto_heal_short",
                    defaultValue: true,
                    sectionKey: "ai.bc.section.controls",
                    descriptionKey: "ai.bc.auto_heal_hint",
                    includeInOverlay: true);
                controlKeys.Add(BaseClassActions.AutoHealKey);
                break;

            case BaseClassUiKind.Melee:
                AddHotkey(builder, hotkeyKeys, "feint", "ai.bc.hotkey.feint",
                    new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                    BaseClassCommands.CommandFeint, MonkActions.Feint.CanonicalId);
                break;

            case BaseClassUiKind.Caster:
                AddHotkey(builder, hotkeyKeys, "addle", "ai.bc.hotkey.addle",
                    new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                    BaseClassCommands.CommandAddle, BlackMageActions.Addle.CanonicalId);
                break;

            case BaseClassUiKind.Ranged:
                AddHotkey(builder, hotkeyKeys, "interrupt", "ai.bc.hotkey.graze",
                    new HotkeyChord(VirtualKeys.VK_1, Control: true, Alt: true),
                    BaseClassCommands.CommandInterrupt, BaseClassArcherActions.HeadGraze.CanonicalId);
                break;
        }

        if (controlKeys.Count > 0)
            builder.AddOverlayPane(new OverlayPane(
                $"{rotationId}-controls",
                "ai.bc.overlay.controls_title",
                OverlayPaneKind.Controls,
                controlKeys.ToArray(),
                DefaultPerRow: 1));
        if (hotkeyKeys.Count > 0)
            builder.AddOverlayPane(new OverlayPane(
                $"{rotationId}-hotkeys",
                "ai.bc.overlay.hotkeys_title",
                OverlayPaneKind.Hotkeys,
                hotkeyKeys.ToArray(),
                DefaultPerRow: 3));

        return builder
            .AddChangelog(
                "1.0.0",
                "2026-12-24",
                "ai.bc.changelog.1_0_0.title",
                "ai.bc.changelog.1_0_0.body")
            .Build();
    }

    private static void AddHotkey(
        AcrStandardUiBuilder builder,
        List<string> keys,
        string key,
        string labelKey,
        HotkeyChord chord,
        string command,
        uint iconActionId)
    {
        builder.AddHotkey(
            key,
            labelKey,
            chord,
            new Binding(BindingKind.Command, command),
            iconActionId: iconActionId,
            includeInOverlay: true);
        keys.Add(key);
    }
}
