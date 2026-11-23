using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Plugin;

namespace AEAssist4.Actions;

// 主界面的框架级技能配置页；所有职业共用同一份配置。
[Module]
internal sealed class ActionsModule(Configuration configuration, IDalamudPluginInterface pluginInterface) : IModule
{
    public ModuleInfo Info { get; } = new("actions", "module.actions", ModuleOrder.Actions); // 技能

    public void DrawContent()
    {
        var settings = configuration.CombatRoutine;
        var threshold = settings.EffectiveSecondWindHpThresholdPercent;
        if (UiInput.SliderInt(App.Loc("actions.second_wind_hp"), ref threshold, 0, CombatRoutineSettings.MaximumSecondWindHpThresholdPercent)) // 内丹血量阈值（%）
        {
            settings.SecondWindHpThresholdPercent = Math.Clamp(threshold, 0, CombatRoutineSettings.MaximumSecondWindHpThresholdPercent);
            configuration.Save(pluginInterface);
        }
        UiTooltip.ForLast(App.Loc("actions.second_wind_hp_hint")); // 启用战斗调度后由框架自动使用内丹，设为 0 关闭
    }

    public void OnSelected() { }
    public void OnDeselected() { }
}
