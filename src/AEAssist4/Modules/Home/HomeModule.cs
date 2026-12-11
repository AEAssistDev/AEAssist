using AEAssist4.CombatRoutine;
using AEAssist4.CombatRoutine.Ui;
using AEAssist4.Config;
using AEAssist4.Framework.Log;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.Framework.Services;
using AEAssist4.Framework.Windows;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Plugin;

namespace AEAssist4.Home;

// Home 模块：验证密钥 → 3 卡片控制面板（战斗状态 / 快捷操作 / 系统健康）。
// [Module] 标在 IModule 实现类上 → 源生成器自动注册 AddSingleton<IModule, HomeModule>()。
[Module]
public class HomeModule : IModule
{
    // 当前阶段只做本机占位校验：设置里存的密钥等于这个常量就视为通过。
    // 换成正式鉴权时只改这一处（读写两个调用点都引用它）。
    private const string PlaceholderAuthKey = "123456";

    private readonly Configuration _config;
    private readonly IDalamudPluginInterface _pluginInterface;
    private readonly ICombatRoutineService _combatRoutine;
    private readonly RotationManager _rotationManager;
    private readonly IMemApiClient _client;
    private readonly IMemApiData _data;
    private readonly IPotionItemResolver _potions;
    private readonly OnlineDataCenter _onlineData;
    private readonly IRotationUiService _rotationUiService;

    private string _inputKey = string.Empty;
    private string _statusMessage = string.Empty;
    private uint _cachedPotionId;
    private string? _cachedPotionName;

    public ModuleInfo Info { get; } = new("home", "module.home", ModuleOrder.Home, "");

    public AuthState State { get; private set; } = AuthState.Unverified;

    public HomeModule(
        Configuration config,
        IDalamudPluginInterface pluginInterface,
        ICombatRoutineService combatRoutine,
        RotationManager rotationManager,
        IMemApiClient client,
        IMemApiData data,
        IPotionItemResolver potions,
        OnlineDataCenter onlineData,
        IRotationUiService rotationUiService)
    {
        _config = config;
        _pluginInterface = pluginInterface;
        _combatRoutine = combatRoutine;
        _rotationManager = rotationManager;
        _client = client;
        _data = data;
        _potions = potions;
        _onlineData = onlineData;
        _rotationUiService = rotationUiService;

        if (!string.IsNullOrEmpty(_config.AuthKey) && _config.AuthKey == PlaceholderAuthKey)
        {
            State = AuthState.Verified;
        }
    }

    public void DrawContent()
    {
        switch (State)
        {
            case AuthState.Unverified:
                DrawUnverified();
                break;
            case AuthState.Verified:
                DrawVerified();
                break;
        }
    }

    public void OnSelected() { }
    public void OnDeselected() { }

    private void DrawUnverified()
    {
        UiText.Wrapped(App.Loc("home.verify_prompt")); // 请输入验证密钥以解锁全部功能：

        UiLayout.Spacer();

        // 回车即提交。这里不套 `unsafe { }`：InputText 的 `ref string` 重载在别的绑定版本里
        // 需要 unsafe 上下文，而 ImGuiEx 里已经把那层封掉了，调用点不再需要。
        var input = _inputKey;
        if (UiInput.Text("##AuthKeyInput", ref input, 256, ImGuiInputTextFlags.EnterReturnsTrue))
        {
            _inputKey = input;
            Verify();
            return;
        }
        _inputKey = input;

        UiLayout.Spacer();

        if (ScaledButton.Draw(App.Loc("home.verify"), widthLogical: 100)) // 验证
            Verify();

        if (!string.IsNullOrEmpty(_statusMessage))
            UiLayout.SameLine(() => StatusBadge.Error(_statusMessage));
    }

    private void DrawVerified()
    {
        UiSectionHeader.Draw(
            App.Loc("home.dashboard_title"), // 控制面板
            () => StatusBadge.Success(App.Loc("home.verified"))); // ✓ 已通过验证

        DrawCombatStatusCard();
        UiLayout.Spacer();
        DrawQuickActionsCard();
        UiLayout.Spacer();
        DrawSystemHealthCard();
    }

    private void DrawCombatStatusCard()
    {
        new Card
        {
            Id = "home-combat-status",
            Label = App.Loc("home.card_combat_status"), // 战斗状态
            ContentsAction = () =>
            {
                var job = _client.CurrentJob;
                var jobText = job is { } currentJob ? currentJob.ToString() : App.Loc("home.job_none"); // 未登录 / 未知
                var acrText = _rotationManager.Snapshot.CurrentRotation?.DisplayName ?? App.Loc("combat.none"); // 无

                MetricGrid.MetricRow(App.Loc("home.job_label"), jobText); // 当前职业：
                MetricGrid.MetricRow(App.Loc("home.acr_label"), acrText, highlight: _rotationManager.Snapshot.CurrentRotation is not null); // 当前 ACR：

                UiLayout.Spacer();

                var currentState = SegmentedStateBar.MapState(
                    _combatRoutine.IsEnabled,
                    _combatRoutine.IsPaused,
                    _combatRoutine.IsStopped);

                var nextState = SegmentedStateBar.Draw(
                    "home-state-bar",
                    currentState,
                    App.Loc("combat.state_run"),   // 运行
                    App.Loc("combat.state_pause"), // 暂停
                    App.Loc("combat.state_stop")); // 停止

                if (nextState != currentState)
                    RotationPanel.ApplyControlState(_combatRoutine, nextState);

                UiLayout.Spacer();
                DrawPotionIndicator(job);
            },
        }.Draw();
    }

    private void DrawPotionIndicator(AEAssist4.CombatRoutine.Contracts.JobId? job)
    {
        var stat = _potions.StatForJob(job);
        if (stat is null)
        {
            MetricGrid.MetricRow(App.Loc("home.potion_label"), App.Loc("home.potion_not_applicable")); // 当前职业不适用
            return;
        }

        var potionId = _potions.ResolveForJob(job);
        if (potionId is { } id && id > 0)
        {
            MetricGrid.MetricRow(App.Loc("home.potion_label"), ResolvePotionName(id), highlight: true);
            return;
        }

        UiText.Disabled(App.Loc("home.potion_label")); // 爆发药：
        UiLayout.SameLine(() => StatusBadge.Warning(App.Loc("home.potion_unset"))); // 未配置当前职业爆发药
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
        new Card
        {
            Id = "home-quick-actions",
            Label = App.Loc("home.card_quick_actions"), // 快捷操作
            ContentsAction = () =>
            {
                var ui = _rotationUiService.Current;
                var hubOpen = ui?.OverlayLayout.HubOpen ?? false;
                var hubLabel = hubOpen
                    ? App.Loc("home.action_close_hub") // 关闭 ACR 总览
                    : App.Loc("home.action_open_hub"); // 打开 ACR 总览

                using (UiLayout.Disabled(ui is null))
                {
                    if (ScaledButton.Draw($"{hubLabel}##home-toggle-hub") && ui is not null)
                        ui.ApplyOverlayLayout(OverlayLayoutEdit.SetHubOpen(ui.OverlayLayout, !hubOpen));
                }

                if (ui is not null && ui.OverlayLayout.Panes.Count > 0)
                {
                    ImGui.SameLine();
                    var anyVisible = AnyOverlayPaneVisible(ui.OverlayLayout);
                    var overlayLabel = anyVisible
                        ? App.Loc("home.action_hide_overlays") // 隐藏浮层
                        : App.Loc("home.action_show_overlays"); // 显示浮层
                    if (ScaledButton.Draw($"{overlayLabel}##home-toggle-overlays"))
                        ui.ApplyOverlayLayout(SetAllOverlayPanesVisible(ui.OverlayLayout, !anyVisible));
                }

                ImGui.SameLine();
                if (ScaledButton.Draw($"{App.Loc("home.action_open_settings")}##home-open-settings")) // 打开宿主设置
                    App.Resolve<ConfigWindow>().IsOpen = true;
            },
        }.Draw();
    }

    private void DrawSystemHealthCard()
    {
        new Card
        {
            Id = "home-system-health",
            Label = App.Loc("home.card_system_health"), // 系统健康
            ContentsAction = () =>
            {
                UiText.Disabled(App.Loc("home.online_data_label")); // 在线数据：
                UiLayout.SameLine(DrawOnlineDataBadge);

                var snapshot = _rotationManager.Snapshot;
                var failedCount = CountFailedLoads(snapshot.Records);
                if (failedCount > 0)
                {
                    UiText.Disabled(App.Loc("home.acr_health_label")); // ACR 装载：
                    UiLayout.SameLine(() => StatusBadge.Warning(App.Loc("home.acr_load_failed_count", failedCount))); // {0} 个 ACR 加载失败
                }
                else
                {
                    MetricGrid.MetricRow(
                        App.Loc("home.acr_health_label"), // ACR 装载：
                        App.Loc("home.acr_health_ok", snapshot.LoadedRotationCount)); // 正常（已加载 {0} 个）
                }

                if (_rotationUiService.Current is { } currentUi && currentUi.OverlayLayout.Clickthrough)
                {
                    UiLayout.Spacer();
                    UiBanner.Warning(App.Loc("combat.overview_clickthrough_active")); // 浮层当前已开启鼠标穿透
                }
            },
        }.Draw();
    }

    private void DrawOnlineDataBadge()
    {
        var s1 = _onlineData.AoeActionsSnapshot;
        var s2 = _onlineData.TankDeathSentenceSnapshot;
        var s3 = _onlineData.InvincibleStatusSnapshot;
        var s4 = _onlineData.NoCastingStatusSnapshot;

        if (s1.IsRefreshing || s2.IsRefreshing || s3.IsRefreshing || s4.IsRefreshing)
        {
            StatusBadge.Info(App.Loc("online_data.checking")); // 正在检查更新
            return;
        }

        if ((s1.Failure is not null && s1.Data is null)
            || (s2.Failure is not null && s2.Data is null)
            || (s3.Failure is not null && s3.Data is null)
            || (s4.Failure is not null && s4.Data is null))
        {
            StatusBadge.Error(App.Loc("online_data.failed")); // 同步失败，暂无可用名单
            return;
        }

        if (s1.Failure is not null || s2.Failure is not null || s3.Failure is not null || s4.Failure is not null)
        {
            StatusBadge.Warning(App.Loc("online_data.cached_after_failure")); // 同步失败，正在使用上次有效名单
            return;
        }

        if (s1.CheckedAtUtc.HasValue || s2.CheckedAtUtc.HasValue || s3.CheckedAtUtc.HasValue || s4.CheckedAtUtc.HasValue)
        {
            StatusBadge.Success(App.Loc("online_data.synced")); // 已同步
            return;
        }

        if (s1.Data is not null || s2.Data is not null || s3.Data is not null || s4.Data is not null)
        {
            StatusBadge.Info(App.Loc("online_data.cached")); // 已读取本地缓存
            return;
        }

        StatusBadge.Info(App.Loc("online_data.waiting")); // 等待首次同步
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

    private void Verify()
    {
        if (string.IsNullOrWhiteSpace(_inputKey))
        {
            _statusMessage = App.Loc("home.err_empty_key"); // 请输入密钥
            return;
        }

        _statusMessage = string.Empty;

        if (_inputKey == PlaceholderAuthKey)
        {
            _config.AuthKey = _inputKey;
            _config.Save(_pluginInterface);
            State = AuthState.Verified;
            CoreLogger.Info("HomeModule: verification passed");
        }
        else
        {
            _statusMessage = App.Loc("home.err_wrong_key"); // 密钥错误，请重试
        }
    }
}
