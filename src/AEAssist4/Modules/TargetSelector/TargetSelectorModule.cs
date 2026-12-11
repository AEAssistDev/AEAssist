using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;

namespace AEAssist4.TargetSelector;

// 目标选择器设置页；选敌运行不依赖页面可见或战斗循环启用。
[Module]
internal sealed class TargetSelectorModule(Configuration configuration, IDalamudPluginInterface pluginInterface) : IModule
{
    private static readonly TargetSelectorPriority[] Priorities = Enum.GetValues<TargetSelectorPriority>();

    public ModuleInfo Info { get; } = new("targetselector", "module.target_selector", ModuleOrder.TargetSelector);
    // 目标选择器

    public void DrawContent()
    {
        var settings = configuration.TargetSelector ??= new TargetSelectorSettings();
        var changed = ConfigCheckbox.Draw(App.Loc("target_selector.enabled"), settings.Enabled, value => settings.Enabled = value); // 自动选择敌人
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.prioritize_attack_markers"), settings.PrioritizeAttackMarkers, value => settings.PrioritizeAttackMarkers = value); // 优先选中攻击标记目标
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.exclude_ignore_markers"), settings.ExcludeIgnoreMarkedTargets, value => settings.ExcludeIgnoreMarkedTargets = value); // 排除带禁止标记的目标
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.exclude_training_dummies"), settings.ExcludeTrainingDummies, value => settings.ExcludeTrainingDummies = value); // 排除训练假人
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.keep_current_target"), settings.KeepCurrentTarget, value => settings.KeepCurrentTarget = value); // 当前有目标时不切换

        UiLayout.Spacer();
        changed |= DrawPriority(settings);
        UiText.Wrapped(App.Loc("target_selector.scenes.help")); // 普通野外按仇恨列表选敌。列表为空时可选未排除的木人。深层迷宫只选已进战的敌人，包括其他玩家拉住的敌人。FATE 只选本场敌人，靠近精英狩猎怪时启用狩猎策略。普通副本使用固定优先级。

        UiLayout.Spacer();
        UiText.Wrapped(App.Loc("target_selector.help")); // 「自动选择敌人」只控制插件是否自动切换或清除硬目标。开启「启用 AoE」后，支持此功能的 ACR 可在副本战斗中为范围技能单独选择目标。手动切换后会短暂保留硬目标，开怪倒计时期间暂停自动切换。
        if (changed)
            configuration.Save(pluginInterface);
    }

    private static bool DrawPriority(TargetSelectorSettings settings)
    {
        var selected = settings.Priority;
        var changed = false;
        UiSelect.Combo(App.Loc("target_selector.priority"), Label(selected), () => // 固定选敌优先级
        {
            foreach (var priority in Priorities)
            {
                if (UiSelect.Selectable(Label(priority), priority == selected) && priority != selected)
                {
                    settings.Priority = priority;
                    changed = true;
                }
            }
        });
        return changed;
    }

    private static string Label(TargetSelectorPriority priority) => priority switch
    {
        TargetSelectorPriority.HighestMaxHp => App.Loc("target_selector.highest_max_hp"), // 最大生命值最高
        TargetSelectorPriority.LowestMaxHp => App.Loc("target_selector.lowest_max_hp"), // 最大生命值最低
        TargetSelectorPriority.HighestCurrentHp => App.Loc("target_selector.highest_current_hp"), // 当前生命值最高
        TargetSelectorPriority.LowestCurrentHp => App.Loc("target_selector.lowest_current_hp"), // 当前生命值最低
        _ => App.Loc("target_selector.nearest") // 离自己最近
    };

    public void OnSelected() { }
    public void OnDeselected() { }
}
