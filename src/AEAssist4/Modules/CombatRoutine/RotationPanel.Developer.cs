using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Log;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.CombatRoutine;

// RotationPanel 的开发者调试面分段：展示 ACR 加载清单、热重载控制、运行期状态与详细诊断树。
internal sealed partial class RotationPanel
{
    // ════════════════════════════════════════════════════════════
    //  开发者面：调试与诊断
    // ════════════════════════════════════════════════════════════

    /// <summary>绘制开发者面：ACR 信息、重载、运行状态、诊断面板。</summary>
    public void DrawDeveloper(CombatRoutineSnapshot combatSnapshot)
    {
        var snapshot = _rotationManager.Snapshot;

        // ── ACR 信息与重载 ──
        using (var infoNode = ImRaii.TreeNode(App.Loc("combat.dev_acr_info"))) // ACR 信息
        {
            if (infoNode)
            {
                UiText.Label(App.Loc("combat.acr_root", snapshot.AcrRootDirectory)); // ACR 目录：{0}
                UiText.Label(App.Loc("combat.acr_loaded", snapshot.LoadedFolderCount, snapshot.LoadedRotationCount)); // 已加载文件夹：{0}，入口：{1}
                UiText.Label(App.Loc("combat.current_rotation", snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none"))); // 当前 ACR：{0}
                if (snapshot.CurrentRotation != null)
                {
                    var current = snapshot.CurrentRotation;
                    UiText.Label(App.Loc("combat.current_rotation_detail", current.FolderName, current.Kind, current.MinLevel, current.MaxLevel)); // 当前 ACR 详情
                }

                if (snapshot.LoadedRotations.Count > 0)
                {
                    UiLayout.Spacer();
                    UiText.Label(App.Loc("combat.acr_entries")); // 已加载 ACR：
                    foreach (var rotation in snapshot.LoadedRotations)
                        UiText.Bullet($"{rotation.FolderName}: {rotation.DisplayName} [{rotation.Kind}] Lv.{rotation.MinLevel}-{rotation.MaxLevel}");
                }

                var records = snapshot.Records;
                var failedCount = 0;
                for (var i = 0; i < records.Count; i++)
                {
                    if (records[i].State == RotationLoadState.Failed)
                        failedCount++;
                }
                if (failedCount > 0)
                {
                    UiLayout.Spacer();
                    UiText.Label(App.Loc("combat.dev_acr_failed", failedCount)); // 加载失败的 ACR（{0}）：
                    for (var i = 0; i < records.Count; i++)
                    {
                        var record = records[i];
                        if (record.State == RotationLoadState.Failed)
                            UiText.Bullet($"{record.FolderName} [{record.Reason}]: {record.Message}");
                    }
                }

                UiLayout.Spacer();

                // 重载按钮
                var reloadRequested = false;
                if (ScaledButton.Draw(App.Loc("combat.reload_all_acr"))) // 重载全部 ACR
                {
                    _rotationManager.ReloadAll();
                    reloadRequested = true;
                }

                UiLayout.SameLine(() =>
                {
                    if (ScaledButton.Draw(App.Loc("combat.reload_acr"))) // 重载指定 ACR
                    {
                        _rotationManager.Reload(_reloadFolderName);
                        reloadRequested = true;
                    }
                });

                UiLayout.SameLine(DrawReloadFolderInput);

                if (reloadRequested)
                    return;
            }
        }

        // ── 运行状态 ──
        using (var stateNode = ImRaii.TreeNode(App.Loc("combat.dev_runtime_state"))) // 运行状态
        {
            if (stateNode)
            {
                UiText.Label(App.Loc("combat.state", $"epoch {combatSnapshot.Epoch}")); // 状态：{0}
                UiText.Label(App.Loc("combat.runtime_flags", combatSnapshot.IsEnabled, combatSnapshot.IsPaused, combatSnapshot.IsStopped)); // 运行标记
                UiText.Label(App.Loc("combat.plan_state", combatSnapshot.PlanState)); // 当前计划：{0}
                UiText.Label(App.Loc("combat.current_action", combatSnapshot.Attempts.LastOrDefault().ActualId)); // 当前动作：{0}
                UiText.Label(App.Loc("combat.current_action_detail", combatSnapshot.Window.CanSubmitGcd, combatSnapshot.Window.CanSubmitOgcd)); // 当前动作详情
                UiText.Label(App.Loc("combat.queue_counts", combatSnapshot.Attempts.Count, combatSnapshot.Window.RemainingWeaveCapacity, combatSnapshot.Window.SubmittedReservations)); // 队列计数

                UiLayout.Spacer();
                if (ScaledButton.Draw(App.Loc("combat.enqueue_sprint"))) // 测试插入冲刺
                    _combatRoutine.RequestSprint();
            }
        }

        // ── 诊断面板 ──
        DrawDiagnostics(snapshot.CurrentRotation?.Ui, combatSnapshot);
    }

    private void DrawDiagnostics(IRotationUiSession? ui, CombatRoutineSnapshot snapshot)
    {
        var expanded = _configuration.CombatRoutine.AuthoringDiagnosticsExpanded;
        ConfigCheckbox.Draw(App.Loc("combat.authoring_diagnostics_enabled"), expanded, value => // 显示开发诊断
        {
            expanded = value;
            _configuration.CombatRoutine.AuthoringDiagnosticsExpanded = value;
            SaveConfiguration();
        });

        UiLayout.SameLine(() => ConfigCheckbox.Draw(App.Loc("combat.verbose_log"), _configuration.CombatRoutine.VerboseLog, value => // 详细日志（含 Debug 级）
        {
            _configuration.CombatRoutine.VerboseLog = value;
            SaveConfiguration();
            if (value)
                CoreLogger.SetMinimumLevel(LogLevel.Debug);
            else
                CoreLogger.ResetMinimumLevel();
            CoreLogger.Info($"ACR verbose log: {(value ? "on" : "off")}");
        }));

        if (!expanded)
            return;

        // TreeNode 标题必须是固定字符串：ImGui 按标题文本做 ID，标题里塞动态数据会让折叠状态每帧丢失。

        // ── 身份 ──
        if (ui is not null)
        {
            using var identityNode = ImRaii.TreeNode(App.Loc("combat.diag_identity_section")); // 身份
            if (identityNode)
            {
                UiText.Label($"Rotation: {ui.Owner.Rotation}");
                UiText.Label($"Session: {ui.SessionKey}");
                UiText.Label($"Publication rev: {ui.Snapshot.Controls.PublicationVersion}");
            }
        }

        // ── 帧发布 ──
        var publish = snapshot.PublishDiagnostics;
        using (var frameNode = ImRaii.TreeNode(App.Loc("combat.diag_frames_section"))) // 帧发布
        {
            if (frameNode)
            {
                UiText.Label($"Published: {publish.PublishedFrames}");
                UiText.Label($"Skipped: {publish.SkippedFrames}");
                if (publish.SkippedFrames > 0)
                {
                    using (UiLayout.Indent())
                    {
                        UiText.Label($"No player: {publish.SkippedNoPlayer}");
                        UiText.Label($"Source fault: {publish.SkippedSourceFault}");
                        UiText.Label($"Capacity overflow: {publish.SkippedCapacityOverflow}");
                        UiText.Label($"Sampler fault: {publish.SkippedActionSamplerFault}");
                        UiText.Label($"Generation skew: {publish.SkippedGenerationSkew}");
                    }
                }

                // 量谱那两路**不是跳帧**（帧照发），所以画在跳过计数外面：丢分区是"这一帧量谱缺失"，
                // 离谱读数是"这个值越界了但照原样带出去了"。
                UiText.Label($"Gauge dropped: {publish.DroppedInvalidGauge} ({publish.GaugeDrop})");
                UiText.Label($"Gauge anomalies: {publish.GaugeAnomalies} ({publish.GaugeAnomaly}={publish.GaugeAnomalyValue})");
            }
        }

        // ── 执行窗口 ──
        var window = snapshot.Window;
        using (var windowNode = ImRaii.TreeNode(App.Loc("combat.diag_window_section"))) // 执行窗口
        {
            if (windowNode)
            {
                UiText.Label($"GCD: {window.CanSubmitGcd}  oGCD: {window.CanSubmitOgcd}  Closed: {window.ClosedForCycle}");
                UiText.Label($"Weaves: {window.ConfirmedWeaveCount}+{window.SubmittedWeaveReservations}/{window.AllowedWeaves}  Remaining: {window.RemainingWeaveCapacity}");
                UiText.Label($"Cycle: {window.GcdCycle}  Remain: {window.GcdRemainingMs}ms  Dur: {window.GcdDurationMs}ms  Lock: {window.AnimationLockRemainingMs}ms");
                UiText.Label($"Second half: {window.SecondHalfOpen}");
            }
        }

        // ── 计划 ──
        using (var planNode = ImRaii.TreeNode(App.Loc("combat.diag_plan_section"))) // 计划
        {
            if (planNode)
            {
                if (snapshot.Plan is { } plan)
                {
                    UiText.Label($"Key: {plan.PlanKey}  State: {plan.State}");
                    UiText.Label($"Step: {plan.StepKey}#{plan.StepIndex}  Retry: {plan.RetryCount}");
                    UiText.Label($"Abort: {plan.AbortReason}  Cancel: {plan.CancellationReason}");

                    if (plan.History.Count > 0)
                    {
                        UiLayout.Spacer();
                        UiText.Label(App.Loc("combat.diag_plan_history", plan.History.Count)); // 计划迁移（共 {0} 条）
                        foreach (var transition in plan.History)
                            UiText.Bullet($"#{transition.Sequence} t={transition.OccurredAtMs} {transition.Kind} step={transition.StepKey} retry={transition.RetryCount} abort={transition.AbortReason} cancel={transition.CancellationReason}");
                    }
                }
                else
                {
                    UiText.Label($"State: {snapshot.PlanState}  (no active plan)");
                }
            }
        }

        // ── 执行历史 ──
        using (var attemptsNode = ImRaii.TreeNode(App.Loc("combat.diag_attempts_section"))) // 执行历史
        {
            if (attemptsNode)
            {
                UiText.Label($"Count: {snapshot.Attempts.Count}");
                foreach (var attempt in snapshot.Attempts)
                    UiText.Bullet($"{attempt.Id.Epoch}:{attempt.Id.Sequence} {attempt.ActionKey.Value} id={attempt.ActualId} {attempt.State} cycle={attempt.GcdCycle} src={attempt.Source}");
            }
        }

        // ── 调度诊断 ──
        using (var diagNode = ImRaii.TreeNode(App.Loc("combat.diag_scheduler_section"))) // 调度诊断
        {
            if (diagNode)
            {
                UiText.Label($"Count: {snapshot.Diagnostics.Count}");
                foreach (var entry in snapshot.Diagnostics)
                    UiText.Bullet(entry);
            }
        }

        // ── 时间轴 ──
        var timelineStatus = _combatRoutine.TimelineStatus;
        using (var timelineNode = ImRaii.TreeNode(App.Loc("combat.diag_timeline_section"))) // 时间轴
        {
            if (timelineNode)
            {
                UiText.Label($"Active: {timelineStatus.ActiveName ?? App.Loc("combat.none")}"); // 无
                UiText.Label($"File: {timelineStatus.ActiveFilePath ?? "-"}");
                UiText.Label($"Outcome: {timelineStatus.LoadOutcome}");
                if (!string.IsNullOrWhiteSpace(timelineStatus.LastDiagnostic))
                    UiText.Label($"Diagnostic: {timelineStatus.LastDiagnostic}");
                UiText.Label($"Phase: {timelineStatus.CurrentPhaseId ?? "-"} ({timelineStatus.PhaseElapsedMs}ms)");
                UiText.Label($"Script: {timelineStatus.ScriptState}");
                if (!string.IsNullOrWhiteSpace(timelineStatus.ScriptTripReason))
                    UiText.Label($"Trip reason: {timelineStatus.ScriptTripReason}");
                UiText.Label($"Recap events: {timelineStatus.RecapEventCount}");
            }
        }
    }

    // "重载指定 ACR"那一行末尾的目录输入框：宽度 180 逻辑像素，改完立刻记住（下次启动还是这个目录）。
    private void DrawReloadFolderInput()
    {
        UiLayout.Width(180f, () =>
        {
            if (UiInput.Text("##CombatRoutineReloadAcrFolder", ref _reloadFolderName, 128))
                SaveLastReloadFolder();
        });
    }

    private void SaveLastReloadFolder()
    {
        if (string.Equals(_configuration.CombatRoutine.LastReloadFolder, _reloadFolderName, StringComparison.Ordinal))
            return;

        _configuration.CombatRoutine.LastReloadFolder = _reloadFolderName;
        SaveConfiguration();
    }
}
