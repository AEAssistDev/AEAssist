using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using AEAssist4.ImGuiEx.Layout;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;

namespace AEAssist4.Actions;

// 主界面的框架级技能配置页；所有职业共用同一份配置。
[Module]
internal sealed class ActionsModule(Configuration configuration, IDalamudPluginInterface pluginInterface) : IModule
{
    private static readonly RaiseTargetScope[] RaiseScopes = Enum.GetValues<RaiseTargetScope>();

    public ModuleInfo Info { get; } = new("actions", "module.actions", ModuleOrder.Actions); // 共通技能

    public void DrawContent()
    {
        var settings = configuration.CombatRoutine;
        var changed = PageUi.Check(App.Loc("actions.queue_manual"), settings.QueueManualActions, value => settings.QueueManualActions = value); // 手动技能插队
        PageUi.Tip(App.Loc("actions.queue_manual_hint")); // ACR 运行时，将 PvE 战斗中手动按下的热栏技能排入下一个可用窗口。地面技能保留原生操作。
        changed |= PageUi.Check(App.Loc("actions.auto_tank_stance"), settings.AutoTankStance, value => settings.AutoTankStance = value); // 自动盾姿
        PageUi.Tip(App.Loc("actions.auto_tank_stance_hint")); // 启用调度后，坦克在 PvE 战斗内外自动开启盾姿，无需选择 ACR。
        PageUi.Space();
        if (PageUi.Native == null)
        {
            PageUi.Divider();
            PageUi.Space();
        }
        PageUi.Section(0, App.Loc("actions.recovery")); // 恢复
        var hpThreshold = settings.EffectiveSecondWindHpThresholdPercent;
        PageUi.Width(220f, () =>
        {
            if (PageUi.Int(App.Loc("actions.second_wind_hp"), ref hpThreshold, 0, CombatRoutineSettings.MaximumSecondWindHpThresholdPercent)) // 内丹血量阈值（%）
            {
                settings.SecondWindHpThresholdPercent = Math.Clamp(hpThreshold, 0, CombatRoutineSettings.MaximumSecondWindHpThresholdPercent);
                changed = true;
            }
        });
        PageUi.Tip(App.Loc("actions.second_wind_hp_hint")); // 启用战斗调度后由框架自动使用内丹，设为 0 关闭

        var mpThreshold = settings.EffectiveLucidDreamingMpThresholdPercent;
        PageUi.Width(220f, () =>
        {
            if (PageUi.Int(App.Loc("actions.lucid_dreaming_mp"), ref mpThreshold, 0, CombatRoutineSettings.MaximumLucidDreamingMpThresholdPercent)) // 醒梦 MP 阈值（%）
            {
                settings.LucidDreamingMpThresholdPercent = Math.Clamp(mpThreshold, 0, CombatRoutineSettings.MaximumLucidDreamingMpThresholdPercent);
                changed = true;
            }
        });
        PageUi.Tip(App.Loc("actions.lucid_dreaming_mp_hint")); // 启用战斗调度后由框架按 MP 阈值自动使用醒梦，设为 0 关闭

        PageUi.Space();
        using var grid = PageUi.Native?.BeginGrid(PageUi.Available >= 620 ? 2 : 1);
        grid?.Column();
        if (PageUi.Native == null)
        {
            PageUi.Divider();
            PageUi.Space();
        }
        PageUi.Section(1, App.Loc("actions.raising")); // 复活
        changed |= PageUi.Check(App.Loc("actions.auto_raise"), settings.AutoRaise, value => settings.AutoRaise = value); // 自动复活
        PageUi.Tip(App.Loc("actions.auto_raise_hint")); // 战斗内外均可按所选范围自动复活，无需选择 ACR
        using (PageUi.Indent())
        using (PageUi.Disabled(!settings.AutoRaise))
        {
            changed |= DrawRaiseScope(settings);
            changed |= PageUi.Check(App.Loc("actions.hardcast_raise"), settings.AllowHardcastRaise, value => settings.AllowHardcastRaise = value); // 允许读条复活
            PageUi.Tip(App.Loc("actions.hardcast_raise_hint")); // 瞬发不可用、停止移动且队伍血量稳定时才读条复活
        }

        grid?.Column();
        if (PageUi.Native == null)
        {
            PageUi.Divider();
            PageUi.Space();
        }
        PageUi.Section(2, App.Loc("actions.movement")); // 移动
        changed |= PageUi.Check(App.Loc("actions.auto_peloton"), settings.AutoPeloton, value => settings.AutoPeloton = value); // 自动速行
        PageUi.Tip(App.Loc("actions.auto_peloton_hint")); // 战斗调度开启时，远敏在 PvE 非战斗移动中自动使用速行

        if (PageUi.Native == null)
        {
            PageUi.Divider();
            PageUi.Space();
        }
        PageUi.Section(3, App.Loc("actions.interrupts")); // 打断
        changed |= PageUi.Check(App.Loc("actions.auto_head_graze"), settings.AutoHeadGraze, value => settings.AutoHeadGraze = value); // 自动伤头
        PageUi.Tip(App.Loc("actions.auto_head_graze_hint")); // 远程物理职业用伤头打断敌人的红色读条
        changed |= PageUi.Check(App.Loc("actions.auto_interject"), settings.AutoInterject, value => settings.AutoInterject = value); // 自动插言
        PageUi.Tip(App.Loc("actions.auto_interject_hint")); // 坦克用插言打断敌人的红色读条

        if (changed)
            configuration.Save(pluginInterface);
    }

    private static bool DrawRaiseScope(CombatRoutineSettings settings)
    {
        var selected = settings.EffectiveRaiseScope;
        var changed = false;
        PageUi.Width(220f, () =>
        {
            PageUi.Combo(App.Loc("actions.raise_scope"), RaiseScopeLabel(selected), () => // 复活范围
            {
                foreach (var scope in RaiseScopes)
                {
                    if (PageUi.Select(RaiseScopeLabel(scope), scope == selected) && scope != selected)
                    {
                        settings.RaiseScope = scope;
                        changed = true;
                    }
                }
            });
        });
        return changed;
    }

    private static string RaiseScopeLabel(RaiseTargetScope scope) => scope switch
    {
        RaiseTargetScope.PartyAndAlliance => App.Loc("actions.raise_scope_party_and_alliance"), // 复活小队和团队成员
        RaiseTargetScope.AllPlayers => App.Loc("actions.raise_scope_all_players"), // 复活所有人
        _ => App.Loc("actions.raise_scope_party_only") // 仅复活小队成员
    };

    public void OnSelected() { }
    public void OnDeselected() { }
}
