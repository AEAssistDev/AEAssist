using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;

namespace AEAssist4.Automation;

// 左侧自动化页面。按辅助职业展开，每个实际动作保存独立开关。
[Module]
internal sealed class AutomationModule(Configuration configuration, IDalamudPluginInterface pluginInterface, IMemApiData data) : IModule
{
    public ModuleInfo Info { get; } = new("automation", "module.automation", ModuleOrder.Automation); // 自动

    public void DrawContent()
    {
        var settings = configuration.DutyActions ??= new();
        var actions = settings.EnabledOccultCrescentActions ??= [];
        UiText.Label(App.Loc("automation.occult_crescent")); // 蜃景幻界新月岛
        var changed = ConfigCheckbox.Draw(App.Loc("automation.occult_crescent.enabled"), settings.OccultCrescentEnabled,
            enabled => settings.OccultCrescentEnabled = enabled); // 自动使用辅助技能
        UiText.Wrapped(App.Loc("automation.occult_crescent.help")); // 战斗循环启用时，按当前辅助职业和技能效果自动出招。各技能默认关闭，变招单独配置。

        foreach (var job in OccultCrescentCatalog.Jobs)
        {
            using var jobId = ImRaii.PushId((int)job.RowId);
            using var section = ImRaii.TreeNode(App.Loc($"automation.phantom_job.{job.RowId}")); // 各辅助职业名称
            if (!section)
                continue;
            foreach (var action in job.Actions)
            {
                using var actionId = ImRaii.PushId((int)action.Id);
                var name = data.GetActionName(action.Id);
                changed |= ConfigCheckbox.Draw(string.IsNullOrWhiteSpace(name) ? $"#{action.Id}" : name,
                    actions.Contains(action.Id), enabled =>
                    {
                        if (enabled)
                            actions.Add(action.Id);
                        else
                            actions.Remove(action.Id);
                    });
                if (action.Id is 41636 or 46598)
                    UiTooltip.ForLast(App.Loc("automation.occult_crescent.followups")); // 至少启用一种后续技能后才会自动发动。预言有落空风险。
                else if (action.Id is 41606 or 41631 or 41633 or 41635)
                    UiTooltip.ForLast(App.Loc("automation.occult_crescent.consumable")); // 自动使用会消耗对应的辅助道具。
                else if (action.Id == 41640)
                    UiTooltip.ForLast(App.Loc("automation.occult_crescent.starfall")); // 陨石会消耗自身最大体力的 90%。
            }
        }

        if (changed)
            configuration.Save(pluginInterface);
    }

    public void OnSelected() { }
    public void OnDeselected() { }
}
