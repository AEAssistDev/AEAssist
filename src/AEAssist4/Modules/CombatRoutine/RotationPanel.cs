using System.Diagnostics;
using System.Globalization;
using System.Numerics;
using AEAssist4.CombatRoutine.Contracts;
using AEAssist4.CombatRoutine.Repository;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using PageBlock = AEAssist4.Framework.Windows.PageBlock;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;

namespace AEAssist4.CombatRoutine;

/// <summary>
/// CombatRoutine 主面板：顶部状态与浮窗快捷发射器 + 单层 3 页签（概览与时间轴 / ACR 仓库 / 开发者）。
/// </summary>
internal sealed partial class RotationPanel
{
    private const float LauncherPillHeight = 24f;
    private const float LauncherPillPadding = 10f;

    internal static readonly string[] MainTabKeys =
    [
        "combat.tab_overview",              // 概览与时间轴
        "combat.tab_timeline_repositories", // 时间轴仓库
        "combat.tab_repositories",          // ACR 仓库
        "combat.tab_dev",                   // 开发者
    ];

    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IBindingDispatcher _bindingDispatcher;
    private readonly Configuration _configuration;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly HotkeyCapture _hotkeyCapture;
    private readonly IMemApiIcon _icons;
    private readonly AcrRepositoryService? _repositoryService;
    private readonly TimelineRepositoryService? _timelineRepositoryService;
    private readonly IRotationUiService? _uiService;
    private readonly IClock? _clock;
    private readonly RuntimePathLayout? _pathLayout;
    private UiToastState _recapCopyToast;
    private string _reloadFolderName;
    private string? _studioLaunchError;

    public RotationPanel(ICombatRoutineService combatRoutine, RotationManager rotationManager,
        IBindingDispatcher bindingDispatcher, Configuration configuration,
        IDalamudPluginInterface pluginInterface, HotkeyCapture hotkeyCapture, IMemApiIcon icons,
        AcrRepositoryService? repositoryService = null, IRotationUiService? uiService = null,
        IClock? clock = null, RuntimePathLayout? pathLayout = null,
        TimelineRepositoryService? timelineRepositoryService = null)
    {
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _bindingDispatcher = bindingDispatcher;
        _configuration = configuration;
        _pluginInterface = pluginInterface;
        _hotkeyCapture = hotkeyCapture;
        _icons = icons;
        _repositoryService = repositoryService;
        _timelineRepositoryService = timelineRepositoryService;
        _uiService = uiService;
        _clock = clock;
        _pathLayout = pathLayout;
        _reloadFolderName = configuration.CombatRoutine.LastReloadFolder;
    }

    private long NowMs() => _clock?.ElapsedMs ?? (_combatRoutine?.Snapshot.LastFrame.Header.SampledAtMs ?? 0L);

    // ════════════════════════════════════════════════════════════
    //  顶部状态与快捷发射器卡片
    // ════════════════════════════════════════════════════════════

    public void DrawHeaderCard()
    {
        var snapshot = _rotationManager.Snapshot;
        var current = snapshot.CurrentRotation;

        new PageBlock
        {
            Id = "combat-header-card",
            ContentsAction = () =>
            {
                DrawControlBar("combat-state-bar", _combatRoutine);
                DrawRotationSelector(snapshot);

                if (_combatRoutine.NoCastingStatusId is { } statusId)
                    PageUi.Warning(App.Loc("combat.no_casting_status", statusId)); // 临时停手（状态 ID {0}）

                if (current is not null)
                {
                    PageUi.Space();
                    DrawQuickLauncherStrip(current);
                }
            },
        }.Draw();
    }

    // 首页和战斗循环页共用一排胶囊。主动攻击是独立权限，不是第四种调度状态。
    internal static void DrawControlBar(string id, ICombatRoutineService combatRoutine)
    {
        const float height = 26f;
        var current = SegmentedStateBar.MapState(combatRoutine.IsEnabled, combatRoutine.IsPaused, combatRoutine.IsStopped);
        var next = PageUi.State(id, current,
            App.Loc("combat.state_run"),   // 运行
            App.Loc("combat.state_pause"), // 暂停
            App.Loc("combat.state_stop"),  // 停止
            height);
        if (next != current)
            ApplyControlState(combatRoutine, next);

        PageUi.Same(0f, 6f * PageUi.Scale);
        var label = App.Loc("combat.proactive_attack"); // 主动攻击
        var enabled = combatRoutine.IsProactiveAttackEnabled;
        if (PageUi.Pill("##proactive-attack", label, enabled, UiColors.StateRunning, PageUi.Measure(label, height, 12f)))
            combatRoutine.IsProactiveAttackEnabled = !enabled;
        PageUi.Tip(App.Loc("combat.proactive_attack_hint")); // 主动攻击仅在调度运行时生效
    }

    internal static void ApplyControlState(ICombatRoutineService combatRoutine, CombatControlState next)
    {
        switch (next)
        {
            case CombatControlState.Running:
                combatRoutine.IsStopped = false;
                combatRoutine.IsPaused = false;
                combatRoutine.IsEnabled = true;
                break;
            case CombatControlState.Paused:
                combatRoutine.IsStopped = false;
                combatRoutine.IsEnabled = true;
                combatRoutine.IsPaused = true;
                break;
            case CombatControlState.Stopped:
                combatRoutine.IsPaused = false;
                combatRoutine.IsStopped = true;
                combatRoutine.IsEnabled = false;
                break;
        }
    }

    private void DrawQuickLauncherStrip(LoadedRotation current)
    {
        var ui = current.Ui;
        var layout = ui.OverlayLayout;
        var accent = OverlayItemHelper.ToVector4(layout.AccentColor);

        var hasHotkeysPane = HasNonEmptyPaneKind(ui.Panes, OverlayPaneKind.Hotkeys);
        var hasControlsPane = HasNonEmptyPaneKind(ui.Panes, OverlayPaneKind.Controls);
        var needSameLine = false;

        if (hasHotkeysPane)
        {
            var hotkeysOn = IsPaneKindVisible(layout, ui.Panes, OverlayPaneKind.Hotkeys);
            var label = App.Loc("combat.launcher_hotkeys"); // 快捷键面板
            var size = PageUi.Measure(label, LauncherPillHeight, LauncherPillPadding);
            if (PageUi.Pill("##launch-hotkeys", label, hotkeysOn, accent, size))
                ui.ApplyOverlayLayout(TogglePaneKindVisible(layout, ui.Panes, OverlayPaneKind.Hotkeys));
            needSameLine = true;
        }

        if (hasControlsPane)
        {
            if (needSameLine)
                PageUi.Same();
            var controlsOn = IsPaneKindVisible(ui.OverlayLayout, ui.Panes, OverlayPaneKind.Controls);
            var label = App.Loc("combat.launcher_controls"); // 开关面板
            var size = PageUi.Measure(label, LauncherPillHeight, LauncherPillPadding);
            if (PageUi.Pill("##launch-controls", label, controlsOn, accent, size))
                ui.ApplyOverlayLayout(TogglePaneKindVisible(ui.OverlayLayout, ui.Panes, OverlayPaneKind.Controls));
            needSameLine = true;
        }

        if (needSameLine)
            PageUi.Same();
        var hubOn = ui.OverlayLayout.HubOpen;
        var hubLabel = App.Loc("combat.launcher_hub"); // ACR 总览
        var hubSize = PageUi.Measure(hubLabel, LauncherPillHeight, LauncherPillPadding);
        if (PageUi.Pill("##launch-hub", hubLabel, hubOn, accent, hubSize))
            ui.ApplyOverlayLayout(OverlayLayoutEdit.SetHubOpen(ui.OverlayLayout, !hubOn));


        var standalonePanels = current.Rotation.StandalonePanels;
        for (var i = 0; i < standalonePanels.Count; i++)
        {
            var panel = standalonePanels[i];
            PageUi.Same();
            var panelShown = IsStandalonePanelShown(ui.OverlayLayout, panel);
            var panelLabel = App.Loc(panel.TitleKey); // 独立面板标题（由 ACR 声明）
            var panelSize = PageUi.Measure(panelLabel, LauncherPillHeight, LauncherPillPadding);
            if (PageUi.Pill($"##launch-panel-{panel.PanelKey}", panelLabel, panelShown, accent, panelSize))
                ui.ApplyOverlayLayout(ToggleStandalonePanelLauncher(ui.OverlayLayout, panel));
        }

        // 状态胶囊的开关排在最后；这一行放不下就换到下一行，不把前面的按钮挤出窗口。
        var capsuleOn = ui.OverlayLayout.CapsuleVisible;
        var capsuleLabel = App.Loc("combat.launcher_capsule"); // 状态胶囊
        var capsuleSize = PageUi.Measure(capsuleLabel, LauncherPillHeight, LauncherPillPadding);
        var rowEnd = PageUi.LastRight + PageUi.Gap + capsuleSize.X;
        if (rowEnd <= PageUi.Right)
            PageUi.Same();
        if (PageUi.Pill("##launch-capsule", capsuleLabel, capsuleOn, accent, capsuleSize))
            ui.ApplyOverlayLayout(OverlayLayoutEdit.SetCapsuleVisible(ui.OverlayLayout, !capsuleOn));
    }

    internal static bool HasPaneKind(IReadOnlyList<OverlayPane> panes, OverlayPaneKind kind)
    {
        for (var i = 0; i < panes.Count; i++)
            if (panes[i].Kind == kind)
                return true;
        return false;
    }

    internal static bool HasNonEmptyPaneKind(IReadOnlyList<OverlayPane> panes, OverlayPaneKind kind)
    {
        for (var i = 0; i < panes.Count; i++)
            if (panes[i].Kind == kind && panes[i].ItemKeys.Count > 0)
                return true;
        return false;
    }

    internal static bool IsPaneKindVisible(OverlayLayout layout, IReadOnlyList<OverlayPane> declared, OverlayPaneKind kind)
    {
        for (var i = 0; i < layout.Panes.Count; i++)
        {
            var row = layout.Panes[i];
            if (FindPaneKind(declared, row.PaneKey) == kind && row.Visible)
                return true;
        }
        return false;
    }

    internal static OverlayLayout TogglePaneKindVisible(OverlayLayout layout, IReadOnlyList<OverlayPane> declared, OverlayPaneKind kind)
    {
        var nextVisible = !IsPaneKindVisible(layout, declared, kind);
        var updated = layout;
        for (var i = 0; i < layout.Panes.Count; i++)
        {
            var row = layout.Panes[i];
            if (FindPaneKind(declared, row.PaneKey) == kind)
                updated = OverlayLayoutEdit.Update(updated, row.PaneKey, p => p with { Visible = nextVisible });
        }
        return updated;
    }

    internal static bool IsStandalonePanelShown(OverlayLayout layout, StandalonePanelDescriptor descriptor)
    {
        for (var i = 0; i < layout.StandalonePanels.Count; i++)
        {
            var p = layout.StandalonePanels[i];
            if (string.Equals(p.PanelKey, descriptor.PanelKey, StringComparison.Ordinal))
                return p.PoppedOut && p.Visible;
        }
        return descriptor.DefaultPoppedOut && descriptor.DefaultOpen;
    }

    internal static OverlayLayout ToggleStandalonePanelLauncher(OverlayLayout layout, StandalonePanelDescriptor descriptor)
    {
        if (IsStandalonePanelShown(layout, descriptor))
            return OverlayLayoutEdit.SetStandalonePanelVisible(layout, descriptor.PanelKey, false);

        for (var i = 0; i < layout.StandalonePanels.Count; i++)
        {
            if (string.Equals(layout.StandalonePanels[i].PanelKey, descriptor.PanelKey, StringComparison.Ordinal))
                return OverlayLayoutEdit.UpdateStandalonePanel(layout, descriptor.PanelKey, p => p with { PoppedOut = true, Visible = true });
        }

        return OverlayLayoutEdit.SetStandalonePanelVisible(layout, descriptor.PanelKey, true);
    }

    private static OverlayPaneKind? FindPaneKind(IReadOnlyList<OverlayPane> declared, string paneKey)
    {
        for (var i = 0; i < declared.Count; i++)
            if (string.Equals(declared[i].Key, paneKey, StringComparison.Ordinal))
                return declared[i].Kind;
        return null;
    }

    // ════════════════════════════════════════════════════════════
    //  页签 1：概览与时间轴
    // ════════════════════════════════════════════════════════════

    public void DrawOverview()
    {
        var snapshot = _rotationManager.Snapshot;
        var current = snapshot.CurrentRotation;

        if (current is null)
        {
            PageUi.Muted(App.Loc("combat.no_rotation_selected")); // 未选择 ACR，请在上方选择或前往「开发者」页签加载
            return;
        }

        var ui = current.Ui;
        if (AcrComponentRenderer.UnsavedSettingsNotice(ui) is { } unsaved)
        {
            PageUi.Warning(App.Loc("combat.settings_unsaved", unsaved)); // 设置未能保存（{0}），重启后会回退；详见日志
            PageUi.Space();
        }

        DrawOverviewCastBlockerBanner();

        DrawAcrSummaryCard(current, ui);
        new PageBlock
        {
            Id = "combat-overview-timeline",
            Label = App.Loc("combat.overview_timeline_card"), // 时间轴与复盘
            ContentsAction = DrawTimelineSelector,
        }.Draw();

        new PageBlock
        {
            Id = "combat-overview-policy",
            Label = App.Loc("combat.overview_policy_card"), // 宿主执行策略
            ContentsAction = () => DrawSchedulingPolicy(ui),
        }.Draw();
    }

    private void DrawOverviewCastBlockerBanner()
    {
        var combat = _combatRoutine.Snapshot;
        if (combat.IsStopped || !combat.IsEnabled)
        {
            PageUi.WarningBox(App.Loc("combat.why_stopped")); // 战斗调度处于停止或未启用状态
            PageUi.Space();
            return;
        }

        if (combat.IsPaused)
        {
            PageUi.WarningBox(App.Loc("combat.why_paused")); // 战斗调度处于暂停状态
            PageUi.Space();
            return;
        }

        if (combat.NoCastingStatusId is { } statusId && statusId != 0)
        {
            PageUi.WarningBox(App.Loc("combat.why_no_casting_status", statusId)); // 检测到停手状态
            PageUi.Space();
            return;
        }

        if (combat.Verdicts.LastFault is { } fault)
        {
            PageUi.ErrorBox(App.Loc("combat.why_last_fault", fault.Kind, fault.Detail, fault.ExceptionType)); // 最近一次边界异常
            PageUi.Space();
        }
        else if (combat.Verdicts.LastSubmitFailure is { } fail)
        {
            PageUi.WarningBox(App.Loc("combat.why_last_submit_fail", fail.Code, fail.ActionKey, fail.Lane, fail.CanSubmitGcd, fail.CanSubmitOgcd, fail.Source)); // 最近一次提交被拒
            PageUi.Space();
        }
    }

    private static void DrawAcrSummaryCard(LoadedRotation current, IRotationUiSession ui)
    {
        var jobs = current.SupportedJobs.Count > 0
            ? string.Join(", ", current.SupportedJobs)
            : App.Loc("combat.none"); // 无

        new PageBlock
        {
            Id = "combat-overview-acr-summary",
            Label = App.Loc("combat.overview_acr_card"), // 当前循环概览
            ContentsAction = () =>
            {
                PageUi.Metric(App.Loc("combat.overview_acr_name"), current.DisplayName, highlight: true); // 名称：
                PageUi.Metric(App.Loc("combat.overview_acr_meta"), $"{current.Kind}  |  Lv.{current.MinLevel}-{current.MaxLevel}  |  {jobs}"); // 规格：

                var layout = ui.OverlayLayout;
                var hotkeysVisible = IsPaneKindVisible(layout, ui.Panes, OverlayPaneKind.Hotkeys);
                var controlsVisible = IsPaneKindVisible(layout, ui.Panes, OverlayPaneKind.Controls);
                var statusText = App.Loc(
                    "combat.overview_popup_status",
                    hotkeysVisible ? App.Loc("combat.overlay_toggle_on") : App.Loc("combat.overlay_toggle_off"),
                    controlsVisible ? App.Loc("combat.overlay_toggle_on") : App.Loc("combat.overlay_toggle_off"),
                    layout.HubOpen ? App.Loc("combat.overlay_toggle_on") : App.Loc("combat.overlay_toggle_off")); // 浮窗状态：热键 {0} · 开关 {1} · 总览 {2}
                PageUi.Muted(statusText);

                if (layout.Clickthrough)
                {
                    PageUi.Warning(App.Loc("combat.overview_clickthrough_active")); // 浮层当前开启了鼠标穿透（可在「ACR 总览 -> 自定义样式」关闭）
                }

                if (!layout.HubOpen)
                {
                    if (PageUi.Button(App.Loc("combat.overview_open_hub"))) // 打开 ACR 总览设置
                        ui.ApplyOverlayLayout(OverlayLayoutEdit.SetHubOpen(layout, true));
                }
            },
        }.Draw();
    }

    // ════════════════════════════════════════════════════════════
    //  选择器、时间轴与宿主执行策略
    // ════════════════════════════════════════════════════════════

    private void DrawRotationSelector(RotationManagerSnapshot snapshot)
    {
        var job = _rotationManager.CurrentJob;
        bool IsAvailable(LoadedRotation rotation) => job is { } currentJob
            && RotationManager.SupportsJob(rotation, currentJob) && !rotation.Rotation.Faulted;

        var preview = snapshot.CurrentRotation is { } current && IsAvailable(current)
            ? current.DisplayName : App.Loc("combat.none"); // 无
        // 先为标签留宽，空间不足时让下拉框换行，不挤掉状态栏。
        var label = App.Loc("combat.select_rotation"); // 选择当前 ACR
        var labelWidth = PageUi.TextWidth(label) + PageUi.Inner;
        var room = PageUi.Right - PageUi.LastRight - PageUi.Gap;
        if (room >= labelWidth + 140f * PageUi.Scale)
            PageUi.Same();
        var width = (PageUi.Available - labelWidth) / PageUi.Scale;
        PageUi.Width(Math.Clamp(width, 80f, 260f), () =>
        {
            PageUi.Combo(label, preview, () =>
            {
                foreach (var rotation in snapshot.LoadedRotations)
                {
                    if (!IsAvailable(rotation))
                        continue;

                    var selected = string.Equals(rotation.Key, snapshot.CurrentRotationKey, StringComparison.OrdinalIgnoreCase);
                    if (PageUi.Select($"{rotation.DisplayName}##{rotation.Key}", selected))
                        _rotationManager.SelectRotationByKey(rotation.Key);
                }
            });
        });
    }

    private void DrawTimelineSelector()
    {
        var status = _combatRoutine.TimelineStatus;
        var candidates = _combatRoutine.TimelineCandidates;
        var activeName = status.ActiveName ?? _combatRoutine.ActiveTimelineName;
        var nowMs = NowMs();

        PageUi.Label(App.Loc("combat.timeline_current", activeName ?? App.Loc("combat.none"))); // 当前时间轴：{0} / 无
        PageUi.RowEnd(() => DrawTimelineScriptBadge(status.ScriptState));

        var phaseName = string.IsNullOrWhiteSpace(status.CurrentPhaseId) ? "-" : status.CurrentPhaseId;
        PageUi.Metric(App.Loc("combat.timeline_phase_label"), $"{phaseName} ({FormatPhaseElapsed(status.PhaseElapsedMs)})"); // 当前阶段与耗时
        PageUi.Metric(App.Loc("combat.timeline_recap_count_label"), status.RecapEventCount.ToString(CultureInfo.InvariantCulture)); // 复盘事件数量

        if (candidates.Count > 1)
        {
            var preview = activeName ?? candidates[0];
            PageUi.Width(260f, () =>
            {
                PageUi.Combo(App.Loc("combat.timeline_select"), preview, () => // 选择时间轴
                {
                    foreach (var candidate in candidates)
                    {
                        var selected = string.Equals(candidate, activeName, StringComparison.Ordinal);
                        if (PageUi.Select($"{candidate}##timeline-{candidate}", selected))
                            _combatRoutine.SelectTimeline(candidate);
                    }
                });
            });
        }

        if (PageUi.Button(App.Loc("combat.timeline_reload"))) // 重载时间轴
            _combatRoutine.ReloadTimeline();

        PageUi.RowEnd(() =>
        {
            if (PageUi.Button(App.Loc("combat.timeline_open_dir"))) // 打开时间轴目录
                OpenTimelinesDirectory(status.TimelinesRootDirectory);
        });

        PageUi.RowEnd(() =>
        {
            if (PageUi.Button(App.Loc("combat.timeline_open_studio"))) // 打开时间轴编辑器
                OpenTimelineStudio(status);
        });

        if (PageUi.Button(App.Loc("combat.timeline_copy_recap"))) // 复制复盘给 AI
        {
            PageUi.Copy(_combatRoutine.BuildTimelineRecapMarkdown());
            _recapCopyToast.Show(App.Loc("combat.copied_toast"), nowMs); // 已复制
        }

        PageUi.Toast(ref _recapCopyToast, nowMs);

        if (!string.IsNullOrWhiteSpace(_studioLaunchError))
            PageUi.Warning(_studioLaunchError);

        if (!string.IsNullOrWhiteSpace(status.LastDiagnostic))
            PageUi.ErrorBox(App.Loc("combat.timeline_load_error", status.LastDiagnostic)); // 时间轴加载失败：{0}

        if (status.ScriptState == TimelineScriptRuntimeState.Tripped)
            PageUi.ErrorBox(App.Loc("combat.timeline_script_tripped", status.ScriptTripReason ?? string.Empty)); // 时间轴脚本已熔断：{0}
    }

    private static void DrawTimelineScriptBadge(TimelineScriptRuntimeState state)
    {
        switch (state)
        {
            case TimelineScriptRuntimeState.Active:
                PageUi.Success(App.Loc("combat.timeline_script_active")); // 脚本运行
                break;
            case TimelineScriptRuntimeState.Tripped:
                PageUi.Error(App.Loc("combat.timeline_script_tripped_badge")); // 脚本熔断
                break;
            default:
                PageUi.Info(App.Loc("combat.timeline_script_none")); // 无脚本
                break;
        }
    }

    private static string FormatPhaseElapsed(long elapsedMs)
    {
        if (elapsedMs <= 0)
            return "00:00.0";
        var totalTenths = elapsedMs / 100;
        var tenths = totalTenths % 10;
        var totalSeconds = totalTenths / 10;
        var minutes = totalSeconds / 60;
        var seconds = totalSeconds % 60;
        return string.Create(CultureInfo.InvariantCulture, $"{minutes:D2}:{seconds:D2}.{tenths:D1}");
    }

    private void OpenTimelineStudio(TimelineRuntimeStatus status)
    {
        var timelinesDir = !string.IsNullOrWhiteSpace(status.TimelinesRootDirectory)
            ? status.TimelinesRootDirectory
            : _pathLayout?.TimelinesDirectory ?? App.TimelinesDirectory;

        string? encounter = null;
        string? job = null;
        if (!string.IsNullOrWhiteSpace(status.ActiveFilePath) && File.Exists(status.ActiveFilePath))
        {
            if (status.ActiveFilePath.EndsWith(".encounter.json", StringComparison.OrdinalIgnoreCase))
                encounter = status.ActiveFilePath;
            else if (status.ActiveFilePath.EndsWith(".job.json", StringComparison.OrdinalIgnoreCase))
                job = status.ActiveFilePath;
        }

        OpenTimelineStudioDirectory(timelinesDir, encounter, job);
    }

    // 以指定时间轴目录启动编辑器；第三方仓库把仓库目录作为根，副本轴/职业轴都在其子目录里被发现。
    private void OpenTimelineStudioDirectory(string? timelinesDir, string? encounterPath, string? jobPath)
    {
        _studioLaunchError = null;
        var skillsDir = !string.IsNullOrEmpty(_pathLayout?.TimelineSkillsDirectory)
            ? _pathLayout.TimelineSkillsDirectory
            : App.TimelineSkillsDirectory;
        var cliDll = string.IsNullOrWhiteSpace(skillsDir)
            ? string.Empty
            : Path.Combine(skillsDir, "cli", "AEAssist4.Timeline.Validator.dll");
        var openBat = string.IsNullOrWhiteSpace(skillsDir)
            ? string.Empty
            : Path.Combine(skillsDir, "open-studio.bat");

        try
        {
            if (!string.IsNullOrWhiteSpace(timelinesDir))
                Directory.CreateDirectory(timelinesDir);

            ProcessStartInfo startInfo;
            if (!string.IsNullOrEmpty(cliDll) && File.Exists(cliDll))
            {
                startInfo = new ProcessStartInfo
                {
                    FileName = "dotnet",
                    WorkingDirectory = skillsDir,
                    UseShellExecute = true,
                };
                startInfo.ArgumentList.Add(cliDll);
                startInfo.ArgumentList.Add("studio");
            }
            else if (!string.IsNullOrEmpty(openBat) && File.Exists(openBat))
            {
                startInfo = new ProcessStartInfo
                {
                    FileName = openBat,
                    WorkingDirectory = skillsDir,
                    UseShellExecute = true,
                };
            }
            else
            {
                _studioLaunchError = App.Loc("combat.timeline_studio_missing", skillsDir); // 未找到时间轴编辑器（目录：{0}）
                CoreLogger.Warning($"Timeline Studio CLI not found under '{skillsDir}'.");
                return;
            }

            if (!string.IsNullOrWhiteSpace(timelinesDir))
            {
                startInfo.ArgumentList.Add("--timelines-dir");
                startInfo.ArgumentList.Add(timelinesDir);
            }

            var acrDir = _rotationManager.AcrRootDirectory;
            if (!string.IsNullOrWhiteSpace(acrDir) && Directory.Exists(acrDir))
            {
                startInfo.ArgumentList.Add("--acr-dir");
                startInfo.ArgumentList.Add(acrDir);
            }

            if (!string.IsNullOrWhiteSpace(encounterPath) && File.Exists(encounterPath))
            {
                startInfo.ArgumentList.Add("--encounter");
                startInfo.ArgumentList.Add(encounterPath);
            }
            else if (!string.IsNullOrWhiteSpace(jobPath) && File.Exists(jobPath))
            {
                startInfo.ArgumentList.Add("--job");
                startInfo.ArgumentList.Add(jobPath);
            }

            using var _ = Process.Start(startInfo);
        }
        catch (Exception ex)
        {
            _studioLaunchError = App.Loc("combat.timeline_studio_launch_failed", ex.Message); // 启动时间轴编辑器失败：{0}
            CoreLogger.Warning($"Failed to launch Timeline Studio: {ex.Message}");
        }
    }

    private static void OpenTimelinesDirectory(string rootDirectory)
    {
        if (string.IsNullOrWhiteSpace(rootDirectory))
            return;

        try
        {
            Directory.CreateDirectory(rootDirectory);
            using var _ = Process.Start(new ProcessStartInfo
            {
                FileName = rootDirectory,
                UseShellExecute = true,
            });
        }
        catch (Exception ex)
        {
            CoreLogger.Warning($"Failed to open timelines directory '{rootDirectory}': {ex.Message}");
        }
    }

    // 供 HotkeyTextureLifetimeTests 直接验证逐帧纹理重采。
    internal ImTextureID? ResolveHotkeyIcon(IRotationUiSession ui, RotationHotkey hotkey)
    {
        var actionId = HotkeyIconResolver.ActionIdFor(ui.Definition, ui.Catalog, hotkey.IconActionId, hotkey.Binding);
        return HotkeyIconResolver.Resolve(_icons, hotkey.IconFile, hotkey.IconId, actionId, _pathLayout?.ResourcesDirectory);
    }

    private void DrawSchedulingPolicy(IRotationUiSession ui)
    {
        PageUi.Check(App.Loc("combat.allow_triple_weave"), _configuration.CombatRoutine.AllowTripleWeave, allowTriple => // 允许第三插
        {
            _configuration.CombatRoutine.AllowTripleWeave = allowTriple;
            SaveConfiguration();
        });
        PageUi.Tip(App.Loc("combat.allow_triple_weave_hint")); // 开启后一次 GCD 里允许安排三个能力技…

        var allowMovementRead = ui.ReadPreference(HostPreferenceKey.AllowMovementActions, SettingValueKind.Bool);
        var allowMovement = allowMovementRead.Kind == HostPreferenceReadKind.Found ? allowMovementRead.Value.Bool : true;
        PageUi.RowEnd(() =>
        {
            PageUi.Check(App.Loc("combat.policy_allow_movement"), allowMovement, next => // 允许移动中释放能力技
                ui.SetPreference(HostPreferenceKey.AllowMovementActions, SettingValue.FromBool(next)));
            PageUi.Tip(App.Loc("combat.policy_allow_movement_hint")); // 移动中释放动作说明
        });

        var safetyRead = ui.ReadPreference(HostPreferenceKey.WeaveSafetyMarginMs, SettingValueKind.FiniteDouble);
        var safetyMs = safetyRead.Kind == HostPreferenceReadKind.Found ? (float)safetyRead.Value.Number : 100f;
        PageUi.Width(200f, () =>
        {
            if (PageUi.Float(App.Loc("combat.policy_weave_safety_ms"), ref safetyMs, 0f, 500f)) // 插槽安全余量（ms）
                ui.SetPreference(HostPreferenceKey.WeaveSafetyMarginMs, SettingValue.FromFiniteDouble(safetyMs));
        });
        PageUi.Tip(App.Loc("combat.policy_weave_safety_ms_hint")); // 插槽安全余量说明及推荐值

        var switchRead = ui.ReadPreference(HostPreferenceKey.TargetSwitchDelayMs, SettingValueKind.FiniteDouble);
        var switchMs = switchRead.Kind == HostPreferenceReadKind.Found ? (float)switchRead.Value.Number : 150f;
        PageUi.Width(200f, () =>
        {
            if (PageUi.Float(App.Loc("combat.policy_target_switch_ms"), ref switchMs, 0f, 1000f)) // 目标切换延迟（ms）
                ui.SetPreference(HostPreferenceKey.TargetSwitchDelayMs, SettingValue.FromFiniteDouble(switchMs));
        });
        PageUi.Tip(App.Loc("combat.policy_target_switch_ms_hint")); // 目标切换延迟说明及推荐值

        PageUi.Divider();
        DrawFrameworkToggle(FrameworkCombatToggle.AutoMitigation);
        PageUi.RowEnd(() => DrawFrameworkToggle(FrameworkCombatToggle.Burst));
        PageUi.RowEnd(() => DrawFrameworkToggle(FrameworkCombatToggle.Aoe));
    }

    private void DrawFrameworkToggle(FrameworkCombatToggle toggle)
    {
        PageUi.Check(App.Loc(toggle.LabelKey), toggle.Read(_combatRoutine), value => // 框架开关名称
            toggle.Write(_combatRoutine, value));
        PageUi.Tip(App.Loc(toggle.DescriptionKey)); // 框架开关说明
    }

    private void SaveConfiguration() => _configuration.Save(_pluginInterface);
}
