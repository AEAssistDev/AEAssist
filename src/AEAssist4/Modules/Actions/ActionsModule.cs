using AEAssist4.Config;
using AEAssist4.Framework.Modules;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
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
        var changed = ConfigCheckbox.Draw(App.Loc("actions.queue_manual"), settings.QueueManualActions, value => settings.QueueManualActions = value); // 手动技能插队
        UiTooltip.ForLast(App.Loc("actions.queue_manual_hint")); // ACR 运行时，将 PvE 战斗中手动按下的热栏技能排入下一个可用窗口。地面技能保留原生操作。
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_tank_stance"), settings.AutoTankStance, value => settings.AutoTankStance = value); // 自动盾姿
        UiTooltip.ForLast(App.Loc("actions.auto_tank_stance_hint")); // 启用调度后，坦克在 PvE 战斗内外自动开启盾姿，无需选择 ACR。
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_autos"), settings.AutoAutos, value => settings.AutoAutos = value); // 自动平 A 管理
        UiTooltip.ForLast(App.Loc("actions.auto_autos_hint")); // 启用战斗调度后，在开怪倒计时或停手抑制期间自动关闭平 A。
        UiLayout.Spacer();
        UiLayout.Divider();
        UiLayout.Spacer();
        UiText.Label(App.Loc("actions.recovery")); // 恢复
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_cleanse"), settings.AutoCleanse, value => settings.AutoCleanse = value); // 自动康复
        UiTooltip.ForLast(App.Loc("actions.auto_cleanse_hint")); // 启用战斗调度后，治疗职业在 PvE 中自动对持有可驱散负面状态的小队成员使用康复，无需选择 ACR。
        var hpThreshold = settings.EffectiveSecondWindHpThresholdPercent;
        UiLayout.Width(220f, () =>
        {
            if (UiInput.SliderInt(App.Loc("actions.second_wind_hp"), ref hpThreshold, 0, CombatRoutineSettings.MaximumSecondWindHpThresholdPercent)) // 内丹血量阈值（%）
            {
                settings.SecondWindHpThresholdPercent = Math.Clamp(hpThreshold, 0, CombatRoutineSettings.MaximumSecondWindHpThresholdPercent);
                changed = true;
            }
        });
        UiTooltip.ForLast(App.Loc("actions.second_wind_hp_hint")); // 启用战斗调度后由框架自动使用内丹，设为 0 关闭

        var mpThreshold = settings.EffectiveLucidDreamingMpThresholdPercent;
        UiLayout.Width(220f, () =>
        {
            if (UiInput.SliderInt(App.Loc("actions.lucid_dreaming_mp"), ref mpThreshold, 0, CombatRoutineSettings.MaximumLucidDreamingMpThresholdPercent)) // 醒梦 MP 阈值（%）
            {
                settings.LucidDreamingMpThresholdPercent = Math.Clamp(mpThreshold, 0, CombatRoutineSettings.MaximumLucidDreamingMpThresholdPercent);
                changed = true;
            }
        });
        UiTooltip.ForLast(App.Loc("actions.lucid_dreaming_mp_hint")); // 启用战斗调度后由框架按 MP 阈值自动使用醒梦，设为 0 关闭

        UiLayout.Spacer();
        UiLayout.Divider();
        UiLayout.Spacer();
        UiText.Label(App.Loc("actions.raising")); // 复活
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_raise"), settings.AutoRaise, value => settings.AutoRaise = value); // 自动复活
        UiTooltip.ForLast(App.Loc("actions.auto_raise_hint")); // 战斗内外均可按所选范围自动复活，无需选择 ACR
        using (UiLayout.Indent())
        using (UiLayout.Disabled(!settings.AutoRaise))
        {
            changed |= DrawRaiseScope(settings);
            changed |= ConfigCheckbox.Draw(App.Loc("actions.hardcast_raise"), settings.AllowHardcastRaise, value => settings.AllowHardcastRaise = value); // 允许读条复活
            UiTooltip.ForLast(App.Loc("actions.hardcast_raise_hint")); // 瞬发不可用、停止移动且队伍血量稳定时才读条复活
        }

        UiLayout.Spacer();
        UiLayout.Divider();
        UiLayout.Spacer();
        UiText.Label(App.Loc("actions.movement")); // 移动
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_peloton"), settings.AutoPeloton, value => settings.AutoPeloton = value); // 自动速行
        UiTooltip.ForLast(App.Loc("actions.auto_peloton_hint")); // 战斗调度开启时，远敏在 PvE 非战斗移动中自动使用速行
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_anti_knockback"), settings.AutoAntiKnockback, value => settings.AutoAntiKnockback = value); // 自动防击退
        UiTooltip.ForLast(App.Loc("actions.auto_anti_knockback_hint")); // 启用战斗调度且接入 BossModReborn 时，在预测击退前自动使用亲疏自行或沉稳咏唱

        UiLayout.Spacer();
        UiLayout.Divider();
        UiLayout.Spacer();
        UiText.Label(App.Loc("actions.interrupts")); // 打断
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_head_graze"), settings.AutoHeadGraze, value => settings.AutoHeadGraze = value); // 自动伤头
        UiTooltip.ForLast(App.Loc("actions.auto_head_graze_hint")); // 远程物理职业用伤头打断敌人的红色读条
        changed |= ConfigCheckbox.Draw(App.Loc("actions.auto_interject"), settings.AutoInterject, value => settings.AutoInterject = value); // 自动插言
        UiTooltip.ForLast(App.Loc("actions.auto_interject_hint")); // 坦克用插言打断敌人的红色读条

        UiLayout.Spacer();
        UiLayout.Divider();
        UiLayout.Spacer();
        UiText.Label(App.Loc("actions.casting")); // 读条
        var castSettleHoldMs = settings.EffectiveCastSettleHoldMs;
        UiLayout.Width(220f, () =>
        {
            if (UiInput.SliderInt(App.Loc("actions.cast_settle_hold_ms"), ref castSettleHoldMs, 0, CombatRoutineSettings.MaximumCastSettleHoldMs)) // 断条防抖窗口（ms）
            {
                settings.CastSettleHoldMs = Math.Clamp(castSettleHoldMs, 0, CombatRoutineSettings.MaximumCastSettleHoldMs);
                changed = true;
            }
        });
        UiTooltip.ForLast(App.Loc("actions.cast_settle_hold_ms_hint")); // 战斗读条因移动被打断后暂缓新读条的时长（ms），仍允许瞬发与能力技；设为 0 关闭
        changed |= ConfigCheckbox.Draw(App.Loc("actions.cancel_cast_on_dead_target"), settings.CancelCastOnDeadTarget, value => settings.CancelCastOnDeadTarget = value); // 自动打断无效目标读条
        UiTooltip.ForLast(App.Loc("actions.cancel_cast_on_dead_target_hint")); // 战斗读条期间若目标已死亡，或复活目标已存活/已有复活状态（148/1140），自动打断当前读条并清理待发队列（忽略坐骑与任务道具）

        if (changed)
            configuration.Save(pluginInterface);
    }

    private static bool DrawRaiseScope(CombatRoutineSettings settings)
    {
        var selected = settings.EffectiveRaiseScope;
        var changed = false;
        UiLayout.Width(220f, () =>
        {
            UiSelect.Combo(App.Loc("actions.raise_scope"), RaiseScopeLabel(selected), () => // 复活范围
            {
                foreach (var scope in RaiseScopes)
                {
                    if (UiSelect.Selectable(RaiseScopeLabel(scope), scope == selected) && scope != selected)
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
