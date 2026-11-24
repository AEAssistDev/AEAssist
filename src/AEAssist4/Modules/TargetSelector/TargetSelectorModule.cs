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
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.exclude_training_dummies"), settings.ExcludeTrainingDummies, value => settings.ExcludeTrainingDummies = value); // 排除训练假人
        changed |= ConfigCheckbox.Draw(App.Loc("target_selector.keep_current_target"), settings.KeepCurrentTarget, value => settings.KeepCurrentTarget = value); // 当前有目标时不切换

        changed |= DrawPriority(settings);
        var range = settings.RangeYalms;
        if (UiInput.SliderInt(App.Loc("target_selector.range"), ref range, TargetSelectorSettings.MinRangeYalms, TargetSelectorSettings.MaxRangeYalms)) // 选敌距离（雅尔姆）
        {
            settings.RangeYalms = range;
            changed = true;
        }

        UiLayout.Spacer();
        UiText.Wrapped(App.Loc("target_selector.help")); // 按优先级自动选敌；副本战斗中联动支持的 ACR 优化AoE收益，保留目标设置与手动宽限期仍有效。
        if (changed)
            configuration.Save(pluginInterface);
    }

    private static bool DrawPriority(TargetSelectorSettings settings)
    {
        using var combo = ImRaii.Combo(App.Loc("target_selector.priority"), Label(settings.Priority)); // 选敌优先级
        if (!combo)
            return false;

        foreach (var priority in Priorities)
            if (UiSelect.Selectable(Label(priority), priority == settings.Priority) && priority != settings.Priority)
            {
                settings.Priority = priority;
                return true;
            }
        return false;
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
