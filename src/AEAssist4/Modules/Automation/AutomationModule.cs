using AEAssist4.Config;
using AEAssist4.Framework.Automation;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using AEAssist4.ImGuiEx.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;
using static AEAssist4.Config.PhantomActionOption;

namespace AEAssist4.Automation;

// 左侧自动化页面。按辅助职业展开，每个实际动作保存独立开关与选项。
[Module]
internal sealed class AutomationModule(Configuration configuration, IDalamudPluginInterface pluginInterface, IMemApiData data, IMemApiAction? actions = null) : IModule
{
    private string _searchQuery = string.Empty;

    public ModuleInfo Info { get; } = new("automation", "module.automation", ModuleOrder.Automation); // 自动

    public void DrawContent()
    {
        var settings = configuration.DutyActions;
        PageUi.Section(0, App.Loc("automation.occult_crescent")); // 蜃景幻界新月岛
        var changed = PageUi.Check(App.Loc("automation.occult_crescent.enabled"), settings.AutoUseOccultCrescentActions,
            enabled => settings.AutoUseOccultCrescentActions = enabled); // 自动使用辅助技能
        PageUi.Wrapped(App.Loc("automation.occult_crescent.help")); // 战斗循环启用时自动使用当前辅助职业的技能。新配置默认勾选所有技能和变招。

        PageUi.Space();
        if (PageUi.Native != null)
            PageUi.Section(1, App.Loc("automation.search_hint")); // 搜索
        _ = PageUi.Search("##AutomationPhantomSearch", App.Loc("automation.search_hint"), ref _searchQuery, 64, logicalWidth: 260f);
        PageUi.Space();

        var query = _searchQuery.Trim();
        var currentRowId = DetectCurrentPhantomJobRowId();
        var shownCount = 0;

        using (PageUi.Disabled(!settings.AutoUseOccultCrescentActions))
        {
            if (currentRowId is { } activeRowId)
            {
                foreach (var job in OccultCrescentCatalog.Jobs)
                {
                    if (job.RowId != activeRowId || !JobMatchesQuery(job, query))
                        continue;
                    shownCount++;
                    changed |= DrawPhantomJob(job, settings, isCurrentEquipped: true);
                    break;
                }
            }

            foreach (var job in OccultCrescentCatalog.Jobs)
            {
                if (currentRowId == job.RowId || !JobMatchesQuery(job, query))
                    continue;
                shownCount++;
                changed |= DrawPhantomJob(job, settings, isCurrentEquipped: false);
            }
        }

        if (shownCount == 0)
            PageUi.Muted(App.Loc("automation.no_matches")); // 没有匹配的辅助职业

        if (changed)
            configuration.Save(pluginInterface);
    }

    private bool DrawPhantomJob(PhantomJob job, DutyActionSettings settings, bool isCurrentEquipped)
    {
        var changed = false;
        using var jobId = PageUi.Id((int)job.RowId);
        var flags = isCurrentEquipped ? ImGuiTreeNodeFlags.DefaultOpen : ImGuiTreeNodeFlags.None;

        PageUi.Tree(App.Loc($"automation.phantom_job.{job.RowId}"), () => // 各辅助职业名称
        {
            if (isCurrentEquipped)
            {
                PageUi.Info(App.Loc("automation.phantom_job.current")); // 当前装备
                PageUi.Space();
            }

            foreach (var action in job.Actions)
            {
                using var actionId = PageUi.Id((int)action.Id);
                var name = data.GetActionName(action.Id);
                changed |= PageUi.Check(string.IsNullOrWhiteSpace(name) ? $"#{action.Id}" : name,
                    settings.IsActionEnabled(action.Id), enabled =>
                    {
                        if (enabled)
                            settings.DisabledOccultCrescentActions.Remove(action.Id);
                        else
                            settings.DisabledOccultCrescentActions.Add(action.Id);
                    });
                if (action.Id is 41636 or 46598)
                    PageUi.Tip(App.Loc("automation.occult_crescent.followups")); // 至少启用一种后续技能后才会自动发动。预言有落空风险。
                else if (action.Id is 41606 or 41631 or 41633 or 41635)
                    PageUi.Tip(App.Loc("automation.occult_crescent.consumable")); // 自动使用会消耗对应的辅助道具。
                else if (action.Id == 41640)
                    PageUi.Tip(App.Loc("automation.occult_crescent.starfall")); // 陨石会消耗自身最大体力的 90%。

                if (action.Options.Length > 0)
                {
                    using (PageUi.Indent())
                        changed |= DrawConditions(settings, action);
                }
            }
        }, flags);

        return changed;
    }

    private bool JobMatchesQuery(PhantomJob job, string query)
    {
        if (query.Length == 0)
            return true;
        if (App.Loc($"automation.phantom_job.{job.RowId}").Contains(query, StringComparison.OrdinalIgnoreCase)) // 辅助职业名匹配
            return true;
        foreach (var action in job.Actions)
        {
            var name = data.GetActionName(action.Id);
            if (!string.IsNullOrWhiteSpace(name) && name.Contains(query, StringComparison.OrdinalIgnoreCase))
                return true;
        }
        return false;
    }

    private uint? DetectCurrentPhantomJobRowId()
    {
        if (actions is null)
            return null;
        var slots = actions.ReadPhantomActions();
        for (var i = 0; i < PhantomActionSlots.Count; i++)
        {
            var id = slots[i];
            if (id == 0)
                continue;
            if (FindJobRowIdForAction(id) is { } direct)
                return direct;
            var changed = actions.CheckActionChange(id);
            if (changed != 0 && changed != id && FindJobRowIdForAction(changed) is { } adjusted)
                return adjusted;
        }
        return null;
    }

    private static uint? FindJobRowIdForAction(uint actionId)
    {
        foreach (var job in OccultCrescentCatalog.Jobs)
        {
            foreach (var action in job.Actions)
            {
                if (action.Id == actionId)
                    return job.RowId;
            }
        }
        return null;
    }

    public void OnSelected() { }
    public void OnDeselected() { }

    private static bool DrawConditions(DutyActionSettings settings, PhantomAction action)
    {
        var changed = false;
        PageUi.Tree(App.Loc("automation.phantom_options"), () => // 使用条件
        {
            var policy = action.Policy(settings);
            var all = settings.OccultCrescentConditions;
            foreach (var option in action.Options)
            {
                var value = policy[option.Key];
                if (!DrawOption(option, ref value))
                    continue;
                if (value == option.Default)
                {
                    if (all.TryGetValue(action.Id, out var overrides) && overrides.Remove(option.Key) && overrides.Count == 0)
                        all.Remove(action.Id);
                }
                else
                {
                    if (!all.TryGetValue(action.Id, out var overrides))
                        all[action.Id] = overrides = [];
                    overrides[option.Key] = Math.Clamp(value, option.Min, option.Max);
                }
                changed = true;
            }

            if (all.ContainsKey(action.Id) && PageUi.Small(App.Loc("automation.phantom_options.reset"))) // 恢复默认条件
                changed |= all.Remove(action.Id);
        });
        return changed;
    }

    private static bool DrawOption(PhantomOptionDefinition option, ref int value)
    {
        var label = OptionLabel(option.Key);
        if (option.Min == 0 && option.Max == 1)
        {
            var enabled = value != 0;
            if (!PageUi.Check(label, enabled, selected => enabled = selected))
                return false;
            value = enabled ? 1 : 0;
            return true;
        }
        var updated = false;
        var current = value;
        PageUi.Width(200f, () =>
        {
            updated = PageUi.Int(label, ref current, option.Min, option.Max);
        });
        value = current;
        return updated;
    }

    private static string OptionLabel(PhantomActionOption option) => option switch
    {
        HpAtMost => App.Loc("automation.phantom_options.hp_at_most"), // HP 不高于（%）
        MpAtMost => App.Loc("automation.phantom_options.mp_at_most"), // MP 不高于（%）
        SelfOnly => App.Loc("automation.phantom_options.self_only"), // 只对自己施放
        OnlyInstant => App.Loc("automation.phantom_options.only_instant"), // 仅在瞬发时使用
        OnlyBoss => App.Loc("automation.phantom_options.only_boss"), // 只对首领使用
        _ => throw new ArgumentOutOfRangeException(nameof(option))
    };
}
