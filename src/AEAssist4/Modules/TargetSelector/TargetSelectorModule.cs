using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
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
        var changed = PageUi.Check(App.Loc("target_selector.enabled"), settings.Enabled, value => settings.Enabled = value); // 自动选择敌人

        if (PageUi.Native != null) PageUi.Divider();
        using (PageUi.Native == null ? PageUi.Indent() : null)
        using (PageUi.Disabled(!settings.Enabled))
        {
            if (PageUi.Native != null)
            {
                PageUi.Section(0, App.Loc("target_selector.priority")); // 优先级
                changed |= DrawPriority(settings);
                PageUi.Space();
            }
            changed |= PageUi.Check(App.Loc("target_selector.prioritize_attack_markers"), settings.PrioritizeAttackMarkers, value => settings.PrioritizeAttackMarkers = value); // 优先选中攻击标记目标
            changed |= PageUi.Check(App.Loc("target_selector.exclude_ignore_markers"), settings.ExcludeIgnoreMarkedTargets, value => settings.ExcludeIgnoreMarkedTargets = value); // 排除带禁止标记的目标
            changed |= PageUi.Check(App.Loc("target_selector.exclude_training_dummies"), settings.ExcludeTrainingDummies, value => settings.ExcludeTrainingDummies = value); // 排除训练假人
            changed |= PageUi.Check(App.Loc("target_selector.keep_current_target"), settings.KeepCurrentTarget, value => settings.KeepCurrentTarget = value); // 当前有目标时不切换
            changed |= PageUi.Check(App.Loc("target_selector.disable_on_death"), settings.DisableOnDeath, value => settings.DisableOnDeath = value); // 死亡时自动关闭
            if (PageUi.Native == null)
            {
                PageUi.Space();
                changed |= DrawPriority(settings);
            }
        }

        PageUi.Space();
        PageUi.InfoBox(App.Loc("target_selector.help")); // 自动选敌与 AoE 选敌说明

        PageUi.Space();
        PageUi.Section(1, App.Loc("target_selector.scenes.title")); // 各场景选敌规则
        PageUi.Bullet(App.Loc("target_selector.scenes.open_world")); // 普通野外规则
        PageUi.Bullet(App.Loc("target_selector.scenes.deep_dungeon")); // 深层迷宫规则
        PageUi.Bullet(App.Loc("target_selector.scenes.fate_hunt")); // FATE 与狩猎规则
        PageUi.Bullet(App.Loc("target_selector.scenes.duty")); // 普通副本规则

        if (changed)
            configuration.Save(pluginInterface);
    }

    private static bool DrawPriority(TargetSelectorSettings settings)
    {
        var selected = settings.Priority;
        var changed = false;
        PageUi.Width(220f, () =>
        {
            PageUi.Combo(App.Loc("target_selector.priority"), Label(selected), () => // 固定选敌优先级
            {
                foreach (var priority in Priorities)
                {
                    if (PageUi.Select(Label(priority), priority == selected) && priority != selected)
                    {
                        settings.Priority = priority;
                        changed = true;
                    }
                }
            });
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
