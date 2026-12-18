using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;

namespace AEAssist4.CombatRoutine;

// 延迟补偿设置面板：首页与战斗概览共用同一套控件与口径。
internal static class LatencyCompensationPanel
{
    internal static void Draw(
        Configuration configuration,
        ICombatRoutineService combatRoutine,
        IRotationUiSession? ui,
        Action saveConfiguration)
    {
        var settings = configuration.CombatRoutine;

        var latencyMs = settings.EffectiveLatencyCompensationMs;
        UiLayout.Width(200f, () =>
        {
            if (UiInput.SliderInt(App.Loc("combat.policy_latency_compensation_ms"), ref latencyMs, 0, CombatRoutineSettings.MaximumLatencyCompensationMs)) // 网络延迟补偿（ms）
            {
                settings.LatencyCompensationMs = Math.Clamp(latencyMs, 0, CombatRoutineSettings.MaximumLatencyCompensationMs);
                saveConfiguration();
            }
        });
        UiTooltip.ForLast(App.Loc("combat.policy_latency_compensation_ms_hint")); // 网络延迟补偿说明

        ConfigCheckbox.Draw(App.Loc("combat.policy_optimize_gcd_offset"), settings.OptimizeGcdOffset, optimize => // 优化 GCD 偏移
        {
            settings.OptimizeGcdOffset = optimize;
            saveConfiguration();
        });
        UiTooltip.ForLast(App.Loc("combat.policy_optimize_gcd_offset_hint")); // 优化 GCD 偏移说明
        if (settings.OptimizeGcdOffset)
        {
            var gcdOffsetMs = settings.EffectiveGcdOffsetMs;
            UiLayout.Width(200f, () =>
            {
                if (UiInput.SliderInt(App.Loc("combat.policy_gcd_offset_ms"), ref gcdOffsetMs, 0, CombatRoutineSettings.MaximumGcdOffsetMs)) // GCD 提前量（ms）
                {
                    settings.GcdOffsetMs = Math.Clamp(gcdOffsetMs, 0, CombatRoutineSettings.MaximumGcdOffsetMs);
                    saveConfiguration();
                }
            });
            UiTooltip.ForLast(App.Loc("combat.policy_gcd_offset_ms_hint")); // GCD 提前量说明
        }

        var gcdQueueWindowMs = settings.EffectiveGcdQueueWindowMs;
        using (UiLayout.Disabled(settings.OptimizeGcdOffset))
        {
            UiLayout.Width(200f, () =>
            {
                if (UiInput.SliderInt(App.Loc("combat.policy_gcd_queue_window_ms"), ref gcdQueueWindowMs, CombatRoutineSettings.MinimumGcdQueueWindowMs, CombatRoutineSettings.MaximumGcdQueueWindowMs)) // GCD 排队窗口（ms）
                {
                    settings.GcdQueueWindowMs = Math.Clamp(gcdQueueWindowMs, CombatRoutineSettings.MinimumGcdQueueWindowMs, CombatRoutineSettings.MaximumGcdQueueWindowMs);
                    saveConfiguration();
                }
            });
        }
        UiTooltip.ForLast(App.Loc("combat.policy_gcd_queue_window_ms_hint")); // GCD 排队窗口说明

        ConfigCheckbox.Draw(App.Loc("combat.policy_ignore_ability_ack"), settings.IgnoreAbilityServerAck, ignore => // 能力技不等服务器确认
        {
            settings.IgnoreAbilityServerAck = ignore;
            saveConfiguration();
        });
        UiTooltip.ForLast(App.Loc("combat.policy_ignore_ability_ack_hint")); // 能力技不等服务器确认说明

        var queueCapMs = settings.EffectiveGcdQueueWindowMs;
        var offsetMs = settings.EffectiveGcdOffsetMs;
        var frameIntervalMs = combatRoutine.OverviewState.FrameIntervalMs;
        if (settings.OptimizeGcdOffset)
        {
            var effectiveMs = EffectiveWindowMs(settings, frameIntervalMs);
            UiText.Label(App.Loc("combat.policy_latency_effective_optimized",
                effectiveMs,
                offsetMs,
                (int)MathF.Round(frameIntervalMs),
                queueCapMs)); // 当前生效窗口：{0} ms（{1} ms 提前量 + {2} ms 平滑帧间隔，上限 {3} ms）
        }
        else
        {
            UiText.Label(App.Loc("combat.policy_latency_effective_queue", queueCapMs)); // 当前生效窗口：{0} ms
        }

        var safetyRead = ui?.ReadPreference(HostPreferenceKey.WeaveSafetyMarginMs, SettingValueKind.FiniteDouble);
        var safetyMarginMs = safetyRead is { Kind: HostPreferenceReadKind.Found } safety && double.IsFinite(safety.Value.Number)
            ? Math.Clamp((float)safety.Value.Number,
                CombatLatencyConstants.MinimumWeaveSafetyMarginMs,
                CombatLatencyConstants.MaximumWeaveSafetyMarginMs)
            : CombatLatencyConstants.DefaultWeaveSafetyMarginMs;
        var totalReserveMs = settings.EffectiveLatencyCompensationMs + safetyMarginMs;
        UiText.Label(App.Loc("combat.policy_latency_total_reserve",
            (int)MathF.Round(totalReserveMs),
            settings.EffectiveLatencyCompensationMs,
            (int)MathF.Round(safetyMarginMs))); // 插槽总预留：{0} ms（延迟 {1} + 安全余量 {2}）

        if (combatRoutine.OverviewState.SuggestedLatencyMs is { } suggestedLatencyMs)
        {
            UiText.Label(App.Loc("combat.policy_latency_suggested",
                (int)Math.Clamp(suggestedLatencyMs, 0L, CombatRoutineSettings.MaximumLatencyCompensationMs))); // 建议延迟：~{0} ms（仅提示，不自动写入设置）
        }
        else
        {
            UiText.Label(App.Loc("combat.policy_latency_suggested_waiting")); // 建议延迟：样本不足（施放能力技后更新）
        }

        if (ScaledButton.Draw(App.Loc("combat.policy_latency_reset"))) // 恢复延迟补偿默认值
        {
            settings.LatencyCompensationMs = null;
            settings.GcdQueueWindowMs = null;
            settings.OptimizeGcdOffset = false;
            settings.GcdOffsetMs = null;
            settings.IgnoreAbilityServerAck = false;
            saveConfiguration();
        }
    }

    // 本帧生效的 GCD 排队窗口（ms）：优化开启时叠加平滑帧间隔，且不超过排队窗口。
    internal static long EffectiveWindowMs(CombatRoutineSettings settings, float frameIntervalMs)
    {
        var queueCapMs = settings.EffectiveGcdQueueWindowMs;
        if (!settings.OptimizeGcdOffset)
            return queueCapMs;
        return (long)MathF.Round(Math.Min(queueCapMs, settings.EffectiveGcdOffsetMs + frameIntervalMs));
    }
}
