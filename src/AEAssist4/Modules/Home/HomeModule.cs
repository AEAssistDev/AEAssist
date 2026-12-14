using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using PageUi = AEAssist4.Framework.Windows.PageUi;
using PageBlock = AEAssist4.Framework.Windows.PageBlock;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.Home;

// 首页显示战斗状态、快捷操作和系统健康。
[Module]
public class HomeModule : IModule
{
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IMemApiClient _client;
    private readonly IMemApiData _data;
    private readonly IPotionItemResolver _potions;
    private readonly OnlineDataCenter _onlineData;
    private readonly IRotationUiService _rotationUiService;

    private uint _cachedPotionId;
    private string? _cachedPotionName;

    public ModuleInfo Info { get; } = new("home", "module.home", ModuleOrder.Home, "");

    public HomeModule(
        ICombatRoutineService combatRoutine,
        RotationManager rotationManager,
        IMemApiClient client,
        IMemApiData data,
        IPotionItemResolver potions,
        OnlineDataCenter onlineData,
        IRotationUiService rotationUiService)
    {
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _client = client;
        _data = data;
        _potions = potions;
        _onlineData = onlineData;
        _rotationUiService = rotationUiService;
    }

    public void DrawContent()
    {
        if (PageUi.Native == null)
        {
            UiSectionHeader.Draw(App.Loc("home.dashboard_title")); // 控制面板
            DrawCombatStatusCard();
            PageUi.Space();
            DrawQuickActionsCard();
            PageUi.Space();
            DrawSystemHealthCard();
            return;
        }
        DrawCombatStatusCard();
        var split = PageUi.Available >= 620 * PageUi.Scale;
        using var table = PageUi.Table("##home-instruments", split ? 2 : 1, ImGuiTableFlags.SizingStretchSame | ImGuiTableFlags.NoPadOuterX);
        if (!table) return;
        PageUi.Column();
        DrawQuickActionsCard();
        PageUi.Column();
        DrawSystemHealthCard();
    }

    public void OnSelected() { }
    public void OnDeselected() { }

    private void DrawCombatStatusCard()
    {
        new PageBlock
        {
            Id = "home-combat-status",
            Label = App.Loc("home.card_combat_status"), // 战斗状态
            ContentsAction = () =>
            {
                var job = _client.CurrentJob;
                var jobText = job is { } currentJob ? currentJob.ToString() : App.Loc("home.job_none"); // 未登录 / 未知
                var acrText = _rotationManager.Snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none"); // 无

                PageUi.Dial(jobText);
                PageUi.Metric(App.Loc("home.job_label"), jobText); // 当前职业
                PageUi.Metric(App.Loc("home.acr_label"), acrText, highlight: _rotationManager.Snapshot.CurrentRotation is not null); // 当前 ACR：

                PageUi.Space();

                RotationPanel.DrawControlBar("home-state-bar", _combatRoutine);

                PageUi.Space();
                DrawPotionIndicator(job);
            },
        }.Draw();
    }

    private void DrawPotionIndicator(AEAssist4.CombatRoutine.Contracts.JobId? job)
    {
        var stat = _potions.StatForJob(job);
        if (stat is null)
        {
            PageUi.Metric(App.Loc("home.potion_label"), App.Loc("home.potion_not_applicable")); // 当前职业不适用
            return;
        }

        var potionId = _potions.ResolveForJob(job);
        if (potionId is { } id && id > 0)
        {
            PageUi.Metric(App.Loc("home.potion_label"), ResolvePotionName(id), highlight: true);
            return;
        }

        PageUi.Muted(App.Loc("home.potion_label")); // 爆发药：
        PageUi.RowEnd(() => PageUi.Warning(App.Loc("home.potion_unset"))); // 未配置当前职业爆发药
    }

    private string ResolvePotionName(uint itemId)
    {
        if (_cachedPotionId == itemId && _cachedPotionName is not null)
            return _cachedPotionName;

        var items = _data.GetPotionItems();
        for (var i = 0; i < items.Count; i++)
        {
            if (items[i].ItemId == itemId)
            {
                _cachedPotionId = itemId;
                _cachedPotionName = items[i].Name;
                return _cachedPotionName;
            }
        }

        _cachedPotionId = itemId;
        _cachedPotionName = $"#{itemId}";
        return _cachedPotionName;
    }

    private void DrawQuickActionsCard()
    {
        new PageBlock
        {
            Id = "home-quick-actions",
            Label = App.Loc("home.card_quick_actions"), // 快捷操作
            ContentsAction = () =>
            {
                var classic = PageUi.Native == null;
                var width = classic ? 0 : PageUi.Available / PageUi.Scale;
                var height = classic ? 0 : 31;
                var ui = _rotationUiService.Current;
                var hubOpen = ui?.OverlayLayout.HubOpen ?? false;
                var hubLabel = hubOpen
                    ? App.Loc("home.action_close_hub") // 关闭 ACR 总览
                    : App.Loc("home.action_open_hub"); // 打开 ACR 总览

                using (PageUi.Disabled(ui is null))
                {
                    if (PageUi.Button($"{hubLabel}##home-toggle-hub", width, height) && ui is not null)
                        ui.ApplyOverlayLayout(OverlayLayoutEdit.SetHubOpen(ui.OverlayLayout, !hubOpen));
                }

                if (ui is not null && ui.OverlayLayout.Panes.Count > 0)
                {
                    if (classic) PageUi.Same();
                    var anyVisible = AnyOverlayPaneVisible(ui.OverlayLayout);
                    var overlayLabel = anyVisible
                        ? App.Loc("home.action_hide_overlays") // 隐藏浮层
                        : App.Loc("home.action_show_overlays"); // 显示浮层
                    if (PageUi.Button($"{overlayLabel}##home-toggle-overlays", width, height))
                        ui.ApplyOverlayLayout(SetAllOverlayPanesVisible(ui.OverlayLayout, !anyVisible));
                }

                if (classic) PageUi.Same();
                var mainWindow = App.Resolve<MainWindow>();
                var settingsLabel = mainWindow.SettingsShowing
                    ? App.Loc("home.action_close_settings") // 关闭宿主设置
                    : App.Loc("home.action_open_settings"); // 打开宿主设置
                if (PageUi.Button($"{settingsLabel}##home-open-settings", width, height))
                    mainWindow.ToggleSettings();

                if (classic) DrawArchiveButton();
            },
        }.Draw();
    }

    private void DrawSystemHealthCard()
    {
        new PageBlock
        {
            Id = "home-system-health",
            Label = App.Loc("home.card_system_health"), // 系统健康
            ContentsAction = () =>
            {
                PageUi.Muted(App.Loc("home.online_data_label")); // 在线数据：
                PageUi.RowEnd(DrawOnlineDataBadge);

                var snapshot = _rotationManager.Snapshot;
                var failedCount = CountFailedLoads(snapshot.Records);
                if (failedCount > 0)
                {
                    PageUi.Muted(App.Loc("home.acr_health_label")); // ACR 装载：
                    PageUi.RowEnd(() => PageUi.Warning(App.Loc("home.acr_load_failed_count", failedCount))); // {0} 个 ACR 加载失败
                }
                else
                {
                    PageUi.Metric(
                        App.Loc("home.acr_health_label"), // ACR 装载：
                        App.Loc("home.acr_health_ok", snapshot.LoadedRotationCount)); // 正常（已加载 {0} 个）
                }

                if (_rotationUiService.Current is { } currentUi && currentUi.OverlayLayout.Clickthrough)
                {
                    PageUi.Space();
                    PageUi.WarningBox(App.Loc("combat.overview_clickthrough_active")); // 浮层当前已开启鼠标穿透
                }
                if (PageUi.Native != null)
                {
                    PageUi.Space();
                    DrawArchiveButton();
                }
            },
        }.Draw();
    }

    private static void DrawArchiveButton()
    {
        var windows = App.Resolve<HostWindowSwitchboard>();
        if (PageUi.Archive(App.Loc("home.archive_open"))) // 职业档案
            windows.ArchiveOpen = !windows.ArchiveOpen;
    }

    private void DrawOnlineDataBadge()
    {
        var s1 = _onlineData.AoeActionsSnapshot;
        var s2 = _onlineData.TankDeathSentenceSnapshot;
        var s3 = _onlineData.InvincibleStatusSnapshot;
        var s4 = _onlineData.NoCastingStatusSnapshot;

        if (s1.IsRefreshing || s2.IsRefreshing || s3.IsRefreshing || s4.IsRefreshing)
        {
            PageUi.Info(App.Loc("online_data.checking")); // 正在检查更新
            return;
        }

        if ((s1.Failure is not null && s1.Data is null)
            || (s2.Failure is not null && s2.Data is null)
            || (s3.Failure is not null && s3.Data is null)
            || (s4.Failure is not null && s4.Data is null))
        {
            PageUi.Error(App.Loc("online_data.failed")); // 同步失败，暂无可用名单
            return;
        }

        if (s1.Failure is not null || s2.Failure is not null || s3.Failure is not null || s4.Failure is not null)
        {
            PageUi.Warning(App.Loc("online_data.cached_after_failure")); // 同步失败，正在使用上次有效名单
            return;
        }

        if (s1.CheckedAtUtc.HasValue || s2.CheckedAtUtc.HasValue || s3.CheckedAtUtc.HasValue || s4.CheckedAtUtc.HasValue)
        {
            PageUi.Success(App.Loc("online_data.synced")); // 已同步
            return;
        }

        if (s1.Data is not null || s2.Data is not null || s3.Data is not null || s4.Data is not null)
        {
            PageUi.Info(App.Loc("online_data.cached")); // 已读取本地缓存
            return;
        }

        PageUi.Info(App.Loc("online_data.waiting")); // 等待首次同步
    }

    private static int CountFailedLoads(IReadOnlyList<RotationLoadRecord> records)
    {
        var count = 0;
        for (var i = 0; i < records.Count; i++)
        {
            if (records[i].State == RotationLoadState.Failed)
                count++;
        }
        return count;
    }

    private static bool AnyOverlayPaneVisible(OverlayLayout layout)
    {
        for (var i = 0; i < layout.Panes.Count; i++)
        {
            if (layout.Panes[i].Visible)
                return true;
        }
        return false;
    }

    private static OverlayLayout SetAllOverlayPanesVisible(OverlayLayout layout, bool visible)
    {
        var updated = layout;
        for (var i = 0; i < layout.Panes.Count; i++)
            updated = OverlayLayoutEdit.Update(updated, layout.Panes[i].PaneKey, p => p with { Visible = visible });
        return updated;
    }
}
