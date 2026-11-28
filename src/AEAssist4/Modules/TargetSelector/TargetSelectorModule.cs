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
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.smart"), settings.SmartMode, value => settings.SmartMode = value); // 智能模式
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.prioritize_attack_markers"), settings.PrioritizeAttackMarkers, value => settings.PrioritizeAttackMarkers = value); // 优先选中攻击标记目标
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.exclude_ignore_markers"), settings.ExcludeIgnoreMarkedTargets, value => settings.ExcludeIgnoreMarkedTargets = value); // 排除带禁止标记的目标
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.exclude_training_dummies"), settings.ExcludeTrainingDummies, value => settings.ExcludeTrainingDummies = value); // 排除训练假人
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.keep_current_target"), settings.KeepCurrentTarget, value => settings.KeepCurrentTarget = value); // 当前有目标时不切换

        if (settings.SmartMode)
        {
            using var advanced = ImRaii.TreeNode(App.Loc("target_selector.advanced")); // 高级选项
            if (advanced)
            {
                changed |= DrawPriority(settings);
                UiText.Wrapped(App.Loc("target_selector.smart_priority_help")); // 在机制、攻击标记和场景优先级相同的候选之间选硬目标。深层迷宫脱战时按距离排序。
            }
        }
        else
        {
            changed |= DrawPriority(settings);
        }

        UiLayout.Spacer();
        if (settings.SmartMode)
            UiText.Wrapped(App.Loc("target_selector.smart_help")); // FATE 只选本场敌人，靠近精英狩猎怪时只选狩猎怪。深层迷宫脱战选最近，进战只选仇恨列表。其他副本优先处理机制，普通野外只选已交战的敌人。
        else
            UiText.Wrapped(App.Loc("target_selector.help")); // 按优先级自动选敌；副本战斗中联动支持的 ACR 优化 AoE 收益，保留目标设置与手动宽限期仍有效。
        if (changed)
            configuration.Save(pluginInterface);
    }

    private static bool DrawPriority(TargetSelectorSettings settings)
    {
        var selected = settings.SmartMode ? settings.SmartPriority : settings.Priority;
        var label = settings.SmartMode
            ? App.Loc("target_selector.smart_priority") // 同级目标偏好
            : App.Loc("target_selector.priority"); // 选敌优先级
        using var combo = ImRaii.Combo(label, Label(selected));
        if (!combo)
            return false;

        if (settings.SmartMode && UiSelect.Selectable(Label(null), selected is null) && selected.HasValue)
        {
            settings.SmartPriority = null;
            return true;
        }

        foreach (var priority in Priorities)
            if (UiSelect.Selectable(Label(priority), priority == selected) && priority != selected)
            {
                if (settings.SmartMode)
                    settings.SmartPriority = priority;
                else
                    settings.Priority = priority;
                return true;
            }
        return false;
    }

    private static string Label(TargetSelectorPriority? priority) => priority switch
    {
        null => App.Loc("target_selector.scene_default"), // 场景默认
        TargetSelectorPriority.HighestMaxHp => App.Loc("target_selector.highest_max_hp"), // 最大生命值最高
        TargetSelectorPriority.LowestMaxHp => App.Loc("target_selector.lowest_max_hp"), // 最大生命值最低
        TargetSelectorPriority.HighestCurrentHp => App.Loc("target_selector.highest_current_hp"), // 当前生命值最高
        TargetSelectorPriority.LowestCurrentHp => App.Loc("target_selector.lowest_current_hp"), // 当前生命值最低
        _ => App.Loc("target_selector.nearest") // 离自己最近
    };

    public void OnSelected() { }
    public void OnDeselected() { }
}
