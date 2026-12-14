using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Framework.Log;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using PageBlock = AEAssist4.Framework.Windows.PageBlock;

namespace AEAssist4.CombatRoutine;

// RotationPanel 的开发者调试面分段：展示 ACR 加载清单、热重载控制、运行期状态与详细诊断树。
internal sealed partial class RotationPanel
{
    // ════════════════════════════════════════════════════════════
    //  开发者面：调试与诊断
    // ════════════════════════════════════════════════════════════

    /// <summary>绘制开发者面：实时诊断卡片、ACR 信息、重载、运行状态、详细诊断面板。</summary>
    public void DrawDeveloper(CombatRoutineSnapshot combatSnapshot)
    {
        var snapshot = _rotationManager.Snapshot;

        DrawWhyNotCastingCard(combatSnapshot, snapshot);
        PageUi.Space();

        // ── ACR 信息与重载 ──
        var reloadRequested = false;
        PageUi.Tree(App.Loc("combat.dev_acr_info"), () => // ACR 信息
        {
            PageUi.Label(App.Loc("combat.acr_root", snapshot.AcrRootDirectory)); // ACR 目录：{0}
            PageUi.Label(App.Loc("combat.acr_loaded", snapshot.LoadedFolderCount, snapshot.LoadedRotationCount)); // 已加载文件夹：{0}，入口：{1}
            PageUi.Label(App.Loc("combat.current_rotation", snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none"))); // 当前 ACR：{0}
            if (snapshot.CurrentRotation != null)
            {
                var current = snapshot.CurrentRotation;
                PageUi.Label(App.Loc("combat.current_rotation_detail", current.FolderName, current.Kind, current.MinLevel, current.MaxLevel)); // 当前 ACR 详情
            }

            if (snapshot.LoadedRotations.Count > 0)
            {
                PageUi.Space();
                PageUi.Label(App.Loc("combat.acr_entries")); // 已加载 ACR：
                foreach (var rotation in snapshot.LoadedRotations)
                    PageUi.Bullet($"{rotation.FolderName}: {rotation.DisplayName} [{rotation.Kind}] Lv.{rotation.MinLevel}-{rotation.MaxLevel}");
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
                PageUi.Space();
                PageUi.Label(App.Loc("combat.dev_acr_failed", failedCount)); // 加载失败的 ACR（{0}）：
                for (var i = 0; i < records.Count; i++)
                {
                    var record = records[i];
                    if (record.State == RotationLoadState.Failed)
                        PageUi.Bullet($"{record.FolderName} [{record.Reason}]: {record.Message}");
                }
            }

            PageUi.Space();

            // 重载按钮
            if (PageUi.Button(App.Loc("combat.reload_all_acr"))) // 重载全部 ACR
            {
                _rotationManager.ReloadAll();
                reloadRequested = true;
            }

            PageUi.RowEnd(() =>
            {
                if (PageUi.Button(App.Loc("combat.reload_acr"))) // 重载指定 ACR
                {
                    _rotationManager.Reload(_reloadFolderName);
                    reloadRequested = true;
                }
            });

            PageUi.RowEnd(DrawReloadFolderInput);
        });
        if (reloadRequested)
            return;

        // ── 运行状态 ──
        PageUi.Tree(App.Loc("combat.dev_runtime_state"), () => // 运行状态
        {
            PageUi.Label(App.Loc("combat.state", $"epoch {combatSnapshot.Epoch}")); // 状态：{0}
            PageUi.Label(App.Loc("combat.runtime_flags", combatSnapshot.IsEnabled, combatSnapshot.IsPaused, combatSnapshot.IsStopped)); // 运行标记
            PageUi.Label(App.Loc("combat.plan_state", combatSnapshot.PlanState)); // 当前计划：{0}
            PageUi.Label(App.Loc("combat.current_action", combatSnapshot.Attempts.LastOrDefault().ActualId)); // 当前动作：{0}
            PageUi.Label(App.Loc("combat.current_action_detail", combatSnapshot.Window.CanSubmitGcd, combatSnapshot.Window.CanSubmitOgcd)); // 当前动作详情
            PageUi.Label(App.Loc("combat.queue_counts", combatSnapshot.Attempts.Count, combatSnapshot.Window.RemainingWeaveCapacity, combatSnapshot.Window.SubmittedReservations)); // 队列计数

            PageUi.Space();
            if (PageUi.Button(App.Loc("combat.enqueue_sprint"))) // 测试插入冲刺
                _combatRoutine.RequestSprint();
        });

        // ── 诊断面板 ──
        DrawDiagnostics(snapshot.CurrentRotation?.Ui, combatSnapshot);
    }

    private void DrawDiagnostics(IRotationUiSession? ui, CombatRoutineSnapshot snapshot)
    {
        var expanded = _configuration.CombatRoutine.AuthoringDiagnosticsExpanded;
        PageUi.Check(App.Loc("combat.authoring_diagnostics_enabled"), expanded, value => // 显示开发诊断
        {
            expanded = value;
            _configuration.CombatRoutine.AuthoringDiagnosticsExpanded = value;
            SaveConfiguration();
        });

        PageUi.RowEnd(() => PageUi.Check(App.Loc("combat.verbose_log"), _configuration.CombatRoutine.VerboseLog, value => // 详细日志（含 Debug 级）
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
            PageUi.Tree(App.Loc("combat.diag_identity_section"), () => // 身份
            {
                PageUi.Label(App.Loc("combat.diag_identity_rotation", ui.Owner.Rotation)); // 循环：{0}
                PageUi.Label(App.Loc("combat.diag_identity_session", ui.SessionKey)); // 会话：{0}
                PageUi.Label(App.Loc("combat.diag_identity_pub_rev", ui.Snapshot.Controls.PublicationVersion)); // 发布版本：{0}
            });
        }

        // ── 帧发布 ──
        var publish = snapshot.PublishDiagnostics;
        PageUi.Tree(App.Loc("combat.diag_frames_section"), () => // 帧发布
        {
            PageUi.Label(App.Loc("combat.diag_frames_published", publish.PublishedFrames)); // 已发布：{0}
            PageUi.Label(App.Loc("combat.diag_frames_skipped", publish.SkippedFrames)); // 已跳过：{0}
            if (publish.SkippedFrames > 0)
            {
                using (PageUi.Indent())
                {
                    PageUi.Label(App.Loc("combat.diag_frames_no_player", publish.SkippedNoPlayer)); // 无本地玩家：{0}
                    PageUi.Label(App.Loc("combat.diag_frames_source_fault", publish.SkippedSourceFault)); // 数据源异常：{0}
                    PageUi.Label(App.Loc("combat.diag_frames_capacity_overflow", publish.SkippedCapacityOverflow)); // 容量溢出：{0}
                    PageUi.Label(App.Loc("combat.diag_frames_sampler_fault", publish.SkippedActionSamplerFault)); // 动作采样异常：{0}
                    PageUi.Label(App.Loc("combat.diag_frames_generation_skew", publish.SkippedGenerationSkew)); // 代次偏移：{0}
                }
            }

            // 量谱那两路**不是跳帧**（帧照发），所以画在跳过计数外面：丢分区是"这一帧量谱缺失"，
            // 离谱读数是"这个值越界了但照原样带出去了"。
            PageUi.Label(App.Loc("combat.diag_frames_gauge_dropped", publish.DroppedInvalidGauge, publish.GaugeDrop)); // 量谱丢弃：{0}（{1}）
            PageUi.Label(App.Loc("combat.diag_frames_gauge_anomalies", publish.GaugeAnomalies, publish.GaugeAnomaly, publish.GaugeAnomalyValue)); // 量谱异常：{0}（{1}={2}）
        });

        // ── 执行窗口 ──
        var window = snapshot.Window;
        PageUi.Tree(App.Loc("combat.diag_window_section"), () => // 执行窗口
        {
            PageUi.Label(App.Loc("combat.diag_window_gates", window.CanSubmitGcd, window.CanSubmitOgcd, window.ClosedForCycle)); // GCD/oGCD/关闸
            PageUi.Label(App.Loc("combat.diag_window_weaves", window.ConfirmedWeaveCount, window.SubmittedWeaveReservations, window.AllowedWeaves, window.RemainingWeaveCapacity)); // 插槽计数
            PageUi.Label(App.Loc("combat.diag_window_timing", window.GcdCycle, window.GcdRemainingMs, window.GcdDurationMs, window.AnimationLockRemainingMs)); // 周期/剩余/总长/动画锁
            PageUi.Label(App.Loc("combat.diag_window_second_half", window.SecondHalfOpen)); // 后半窗开放
        });

        // ── 计划 ──
        PageUi.Tree(App.Loc("combat.diag_plan_section"), () => // 计划
        {
            if (snapshot.Plan is { } plan)
            {
                PageUi.Label(App.Loc("combat.diag_plan_key_state", plan.PlanKey, plan.State)); // 标识与状态
                PageUi.Label(App.Loc("combat.diag_plan_step", plan.StepKey, plan.StepIndex, plan.RetryCount)); // 步骤与重试
                PageUi.Label(App.Loc("combat.diag_plan_abort_cancel", plan.AbortReason, plan.CancellationReason)); // 中止与取消

                if (plan.History.Count > 0)
                {
                    PageUi.Space();
                    PageUi.Label(App.Loc("combat.diag_plan_history", plan.History.Count)); // 计划迁移（共 {0} 条）
                    foreach (var transition in plan.History)
                        PageUi.Bullet(App.Loc("combat.diag_plan_transition_entry", transition.Sequence, transition.OccurredAtMs, transition.Kind, transition.StepKey, transition.RetryCount, transition.AbortReason, transition.CancellationReason)); // 计划迁移明细
                }
            }
            else
            {
                PageUi.Label(App.Loc("combat.diag_plan_none", snapshot.PlanState)); // 状态：{0}（当前无激活计划）
            }
        });

        // ── 执行历史 ──
        PageUi.Tree(App.Loc("combat.diag_attempts_section"), () => // 执行历史
        {
            PageUi.Label(App.Loc("combat.diag_count", snapshot.Attempts.Count)); // 数量：{0}
            foreach (var attempt in snapshot.Attempts)
                PageUi.Bullet(App.Loc("combat.diag_attempt_entry", attempt.Id.Epoch, attempt.Id.Sequence, attempt.ActionKey.Value, attempt.ActualId, attempt.State, attempt.GcdCycle, attempt.Source)); // 尝试记录明细
        });

        // ── 调度诊断 ──
        PageUi.Tree(App.Loc("combat.diag_scheduler_section"), () => // 调度诊断
        {
            PageUi.Label(App.Loc("combat.diag_count", snapshot.Diagnostics.Count)); // 数量：{0}
            foreach (var entry in snapshot.Diagnostics)
                PageUi.Bullet(entry);
        });

        // ── 时间轴 ──
        var timelineStatus = _combatRoutine.TimelineStatus;
        PageUi.Tree(App.Loc("combat.diag_timeline_section"), () => // 时间轴
        {
            PageUi.Label(App.Loc("combat.diag_timeline_active", timelineStatus.ActiveName ?? App.Loc("combat.none"))); // 当前时间轴：{0}
            PageUi.Label(App.Loc("combat.diag_timeline_file", timelineStatus.ActiveFilePath ?? "-")); // 文件路径：{0}
            PageUi.Label(App.Loc("combat.diag_timeline_outcome", timelineStatus.LoadOutcome)); // 加载结果：{0}
            if (!string.IsNullOrWhiteSpace(timelineStatus.LastDiagnostic))
                PageUi.Label(App.Loc("combat.diag_timeline_diagnostic", timelineStatus.LastDiagnostic)); // 诊断信息：{0}
            PageUi.Label(App.Loc("combat.diag_timeline_phase", timelineStatus.CurrentPhaseId ?? "-", timelineStatus.PhaseElapsedMs)); // 当前阶段：{0}（{1}ms）
            PageUi.Label(App.Loc("combat.diag_timeline_script", timelineStatus.ScriptState)); // 脚本状态：{0}
            if (!string.IsNullOrWhiteSpace(timelineStatus.ScriptTripReason))
                PageUi.Label(App.Loc("combat.diag_timeline_trip_reason", timelineStatus.ScriptTripReason)); // 熔断原因：{0}
            PageUi.Label(App.Loc("combat.diag_timeline_recap_events", timelineStatus.RecapEventCount)); // 复盘事件：{0}
        });
    }

    private static void DrawWhyNotCastingCard(CombatRoutineSnapshot combat, RotationManagerSnapshot rotations)
    {
        new PageBlock
        {
            Id = "combat-dev-why-not-casting",
            Label = App.Loc("combat.why_not_casting_title"), // 为什么没有释放技能？
            ContentsAction = () =>
            {
                if (combat.IsStopped || !combat.IsEnabled)
                    PageUi.WarningBox(App.Loc("combat.why_stopped")); // 战斗调度已停止或未启用
                else if (combat.IsPaused)
                    PageUi.WarningBox(App.Loc("combat.why_paused")); // 战斗调度已暂停
                else if (combat.NoCastingStatusId is { } statusId && statusId != 0)
                    PageUi.WarningBox(App.Loc("combat.why_no_casting_status", statusId)); // 检测到停手状态
                else if (rotations.CurrentRotation is null)
                    PageUi.WarningBox(App.Loc("combat.why_no_rotation")); // 未选择 ACR
                else
                    PageUi.Success(App.Loc("combat.why_running_ok")); // 调度器运行中

                var w = combat.Window;
                var gcdText = w.CanSubmitGcd ? App.Loc("combat.why_ready") : App.Loc("combat.why_blocked"); // 可提交 / 不可用
                var ogcdText = w.CanSubmitOgcd ? App.Loc("combat.why_ready") : App.Loc("combat.why_blocked"); // 可提交 / 不可用
                PageUi.Metric(
                    App.Loc("combat.why_window_label"), // 执行窗口：
                    App.Loc("combat.why_window_value", gcdText, ogcdText, w.ClosedForCycle, w.AnimationLockRemainingMs, w.RemainingWeaveCapacity, w.AllowedWeaves)); // 窗口汇总

                var ts = combat.TargetSelection;
                PageUi.Metric(
                    App.Loc("combat.why_target_label"), // 选敌准入：
                    App.Loc("combat.why_target_value", ts.Rejected, ts.RejectedDead, ts.RejectedNotTargetable, ts.RejectedBlocked, ts.RejectedNotCurrentTarget, ts.RejectedNotHostile, ts.RejectedNotListed, ts.RejectedMissing, ts.EnemyListUnavailableFrames)); // 选敌计数汇总

                var verdicts = combat.Verdicts;
                if (!verdicts.DiagnosticsEnabled)
                {
                    PageUi.Muted(App.Loc("combat.why_verdicts_disabled")); // 调度裁决诊断未开启
                    return;
                }

                PageUi.Label(App.Loc("combat.why_verdicts_counts", verdicts.SubmitOkCount, verdicts.SubmitFailureCount, verdicts.PlanAbortCount)); // 提交/被拒/中止计数
                if (verdicts.LastFault is { } fault)
                    PageUi.ErrorBox(App.Loc("combat.why_last_fault", fault.Kind, fault.Detail, fault.ExceptionType)); // 边界异常
                if (verdicts.LastSubmitFailure is { } fail)
                    PageUi.Bullet(App.Loc("combat.why_last_submit_fail", fail.Code, fail.ActionKey, fail.Lane, fail.CanSubmitGcd, fail.CanSubmitOgcd, fail.Source)); // 最近提交被拒
                if (verdicts.LastCastBlock is { } castBlock)
                    PageUi.Bullet(App.Loc("combat.why_last_cast_block", castBlock.ActionKey.Value, castBlock.CastTimeMs, castBlock.Movement)); // 最近读条暂缓
                if (verdicts.LastPlanWindowBlock is { } planWin)
                    PageUi.Bullet(App.Loc("combat.why_last_plan_window", planWin.PlanKey, planWin.StepKey, planWin.ActionKey)); // 计划窗口受阻
                if (verdicts.LastPlanWait is { } planWait)
                    PageUi.Bullet(App.Loc("combat.why_last_plan_wait", planWait.PlanKey, planWait.StepKey)); // 计划等待中
                if (verdicts.LastNoDecision is { } noDec)
                    PageUi.Bullet(App.Loc("combat.why_last_no_decision", noDec.ForMs, noDec.Stopped, noDec.RulesDecided, noDec.RulesEvaluated)); // 无决策输出
                if (verdicts.LastRequestRejected is { } reqRej)
                    PageUi.Bullet(App.Loc("combat.why_last_req_rejected", reqRej.SourceKey, reqRej.ActionKey, reqRej.Outcome, reqRej.Reason)); // 请求被拒
                if (verdicts.LastSubmitOk is { } ok)
                    PageUi.Bullet(App.Loc("combat.why_last_submit_ok", ok.ActionKey, ok.ActualId, ok.Lane, ok.Source)); // 最近成功提交
            },
        }.Draw();
    }

    // "重载指定 ACR"那一行末尾的目录输入框：宽度 180 逻辑像素，改完立刻记住（下次启动还是这个目录）。
    private void DrawReloadFolderInput()
    {
        PageUi.Width(180f, () =>
        {
            if (PageUi.Input("##CombatRoutineReloadAcrFolder", ref _reloadFolderName, 128))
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
