using System.Collections.Immutable;
using System.Globalization;
using System.Text.Json;
using AEAssist4.Config;
using AEAssist4.Framework.MemApi;
using AEAssist4.Framework.Modules;
using AEAssist4.Framework.OnlineData;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Layout;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;
using Dalamud.Plugin;
using Dalamud.Utility;

namespace AEAssist4.OnlineData;

// 在线数据中心页面。同步状态取自后台快照，排序、筛选和本地名称只在列表变化时更新。
[Module]
internal sealed class OnlineDataModule(OnlineDataCenter dataCenter, EnemyAoeRecorder recorder, IMemApiData gameData,
    Configuration configuration, IDalamudPluginInterface pluginInterface) : IModule
{
    private const string ResourcePageRoot = "https://github.com/aeassist-acr/Resource/blob/main/";
    private const int PageSize = 12;
    private IReadOnlySet<uint>? _displayedData;
    private uint[] _orderedIds = [];
    private uint[] _filteredIds = [];
    private (string Id, string? Name)[] _rows = [];
    private string _filter = string.Empty;
    private int _page;
    private int PageCount => (_filteredIds.Length + PageSize - 1) / PageSize;

    public ModuleInfo Info { get; } = new("online_data", "module.online_data", ModuleOrder.OnlineData);
    // 在线数据中心

    public void DrawContent()
    {
        string[] labels =
        [
            App.Loc("online_data.aoe_actions"), // 群攻技能
            App.Loc("online_data.tank_death_sentence"), // 坦克死刑
            App.Loc("online_data.recordings") // 本地记录
        ];
        switch (SegmentedTabs.Draw("##online-data-tabs", labels))
        {
            case 0:
                DrawOnlineList(OnlineDataCenter.AoeActionsFile, dataCenter.AoeActionsSnapshot);
                break;
            case 1:
                DrawOnlineList(OnlineDataCenter.TankDeathSentenceFile, dataCenter.TankDeathSentenceSnapshot);
                break;
            default:
                DrawRecordings();
                break;
        }
    }

    private void DrawOnlineList(string fileName, OnlineResourceSnapshot<ImmutableHashSet<uint>> snapshot)
    {
        if (ScaledButton.Small(fileName))
            Util.OpenLink(ResourcePageRoot + fileName);
        UiTooltip.ForLast(App.Loc("online_data.open_source")); // 在 GitHub 查看数据源

        DrawSyncStatus(snapshot);
        if (snapshot.DownloadedAtUtc is { } downloaded)
            UiText.Disabled(App.Loc("online_data.downloaded_at", FormatTime(downloaded))); // 数据下载于 {0}
        if (snapshot.CheckedAtUtc is { } checkedAt)
            UiText.Disabled(App.Loc("online_data.checked_at", FormatTime(checkedAt))); // 最近检查 {0}

        if (snapshot.Data is { } ids)
            DrawList(ids);
    }

    private void DrawRecordings()
    {
        ConfigCheckbox.Draw(App.Loc("online_data.record_enemy_aoes"), configuration.RecordEnemyAoes, enabled => // 记录敌方群攻
        {
            configuration.RecordEnemyAoes = enabled;
            configuration.Save(pluginInterface);
        });
        UiTooltip.ForLast(App.Loc("online_data.record_hint")); // 记录至少四人小队全员受伤的未收录敌方读条。记录仅保存在本地。
        if (recorder.CaptureFailure is { } failure)
        {
            StatusBadge.Error(App.Loc("online_data.record_unavailable")); // 群攻记录不可用
            UiTooltip.ForLast(failure);
        }

        var ids = recorder.Recorded;
        if (ids.Count == 0)
        {
            UiText.Disabled(App.Loc("online_data.no_recordings")); // 暂无本地记录
            return;
        }

        if (ScaledButton.Small(App.Loc("online_data.copy_recorded_ids"))) // 复制记录 ID（JSON）
            ImGui.SetClipboardText(JsonSerializer.Serialize(ids));

        DrawList(ids);
    }

    private void DrawList(IReadOnlySet<uint> ids)
    {

        if (!ReferenceEquals(_displayedData, ids))
        {
            _displayedData = ids;
            _orderedIds = [.. ids.Order()];
            ApplyFilter(resetPage: false);
        }

        UiLayout.Divider();
        UiLayout.Row(
            () => UiLayout.Width(126, () =>
            {
                if (UiInput.Text(App.Loc("online_data.search_id") + "##AoeActionId", ref _filter, 10, ImGuiInputTextFlags.CharsDecimal)) // 搜索技能 ID
                    ApplyFilter(resetPage: true);
            }),
            () => UiText.Disabled(App.Loc("online_data.action_count", _filteredIds.Length, _orderedIds.Length))); // 显示 {0} / {1} 条

        if (_filteredIds.Length == 0)
        {
            UiText.Disabled(App.Loc("online_data.no_matches")); // 没有匹配的技能 ID
            return;
        }

        if (PageCount > 1)
            DrawPagination();

        DrawActions();
    }

    private static void DrawSyncStatus(OnlineResourceSnapshot<ImmutableHashSet<uint>> snapshot)
    {
        if (snapshot.IsRefreshing)
        {
            StatusBadge.Info(App.Loc("online_data.checking")); // 正在检查更新
        }
        else if (snapshot.Failure is { } failure)
        {
            if (snapshot.Data is null)
                StatusBadge.Error(App.Loc("online_data.failed")); // 同步失败，暂无可用名单
            else
                StatusBadge.Warning(App.Loc("online_data.cached_after_failure")); // 同步失败，正在使用上次有效名单
            UiTooltip.ForLast(failure);
        }
        else if (snapshot.CheckedAtUtc.HasValue)
        {
            StatusBadge.Success(App.Loc("online_data.synced")); // 已同步
        }
        else if (snapshot.Data is not null)
        {
            StatusBadge.Info(App.Loc("online_data.cached")); // 已读取本地缓存
        }
        else
        {
            UiText.Disabled(App.Loc("online_data.waiting")); // 等待首次同步
        }
    }

    private void DrawPagination()
    {
        using (ImRaii.Disabled(_page == 0))
        {
            if (ScaledButton.Small(App.Loc("online_data.previous_page"))) // 上一页
                SelectPage(_page - 1);
        }
        UiLayout.SameLine(() => UiText.Disabled(App.Loc("online_data.page", _page + 1, PageCount))); // 第 {0} / {1} 页
        UiLayout.SameLine(() =>
        {
            using var disabled = ImRaii.Disabled(_page + 1 >= PageCount);
            if (ScaledButton.Small(App.Loc("online_data.next_page"))) // 下一页
                SelectPage(_page + 1);
        });
    }

    private void DrawActions()
    {
        using var table = ImRaii.Table("##AoeActions", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH);
        if (!table)
            return;

        ImGui.TableSetupColumn(App.Loc("online_data.action_id"), ImGuiTableColumnFlags.WidthFixed); // 技能 ID
        ImGui.TableSetupColumn(App.Loc("online_data.action_name"), ImGuiTableColumnFlags.WidthStretch); // 技能名称
        ImGui.TableHeadersRow();
        foreach (var (id, name) in _rows)
        {
            ImGui.TableNextRow();
            ImGui.TableNextColumn();
            UiText.Label(id);
            ImGui.TableNextColumn();
            if (string.IsNullOrWhiteSpace(name))
                UiText.Disabled("–");
            else
                UiText.Label(name);
        }
    }

    private void ApplyFilter(bool resetPage)
    {
        _filteredIds = _filter.Length == 0
            ? _orderedIds
            : [.. _orderedIds.Where(id => FormatId(id).StartsWith(_filter, StringComparison.Ordinal))];
        SelectPage(resetPage ? 0 : _page);
    }

    private void SelectPage(int page)
    {
        _page = Math.Clamp(page, 0, Math.Max(PageCount - 1, 0));
        var start = _page * PageSize;
        var count = Math.Min(PageSize, _filteredIds.Length - start);
        _rows = new (string, string?)[count];
        for (var i = 0; i < count; i++)
        {
            var id = _filteredIds[start + i];
            _rows[i] = (FormatId(id), gameData.GetActionName(id));
        }
    }

    private static string FormatId(uint id) => id.ToString(CultureInfo.InvariantCulture);

    private static string FormatTime(DateTimeOffset time) => time.ToLocalTime().ToString("g", CultureInfo.CurrentCulture);

    public void OnSelected() { }
    public void OnDeselected() { }
}
