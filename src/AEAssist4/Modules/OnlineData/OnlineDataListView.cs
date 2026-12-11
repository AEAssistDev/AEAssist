using System.Globalization;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.OnlineData;

// 每份名单持有自己的搜索和翻页状态，只有快照、筛选或页码变化时才更新本地名称。
internal sealed class OnlineDataListView(Func<uint, string?> findName, bool showStatuses = false)
{
    private const int PageSize = 12;
    private IReadOnlySet<uint>? _displayedData;
    private (uint Id, string IdText, string? Name)[] _orderedEntries = [];
    private (uint Id, string IdText, string? Name)[] _filteredEntries = [];
    private (string Id, string? Name)[] _rows = [];
    private string _filter = string.Empty;
    private int _page;
    private int PageCount => (_filteredEntries.Length + PageSize - 1) / PageSize;

    public void Draw(string id, IReadOnlySet<uint> ids)
    {
        using var scope = ImRaii.PushId(id);
        if (!ReferenceEquals(_displayedData, ids))
        {
            _displayedData = ids;
            var orderedIds = ids.Order().ToArray();
            var entries = new (uint Id, string IdText, string? Name)[orderedIds.Length];
            for (var i = 0; i < orderedIds.Length; i++)
            {
                var entryId = orderedIds[i];
                entries[i] = (entryId, FormatId(entryId), findName(entryId));
            }
            _orderedEntries = entries;
            ApplyFilter(_page);
        }

        UiLayout.Divider();
        var searchHint = showStatuses
            ? App.Loc("online_data.search_status_hint") // 搜索状态名称或 ID
            : App.Loc("online_data.search_action_hint"); // 搜索技能名称或 ID
        if (UiSearchInput.Draw("##OnlineDataSearch", searchHint, ref _filter, 128, logicalWidth: 240f))
            ApplyFilter(0);

        UiLayout.SameLine(() => UiText.Disabled(App.Loc("online_data.entry_count", _filteredEntries.Length, _orderedEntries.Length))); // 显示 {0} / {1} 条

        if (_filteredEntries.Length == 0)
        {
            UiText.Disabled(App.Loc("online_data.no_matches")); // 没有匹配的条目
            return;
        }

        if (PageCount > 1)
            DrawPagination();

        DrawRows();
    }

    private void DrawPagination()
    {
        using (UiLayout.Disabled(_page == 0))
        {
            if (ScaledButton.Small(App.Loc("online_data.previous_page"))) // 上一页
                SelectPage(_page - 1);
        }
        UiLayout.SameLine(() => UiText.Disabled(App.Loc("online_data.page", _page + 1, PageCount))); // 第 {0} / {1} 页
        UiLayout.SameLine(() =>
        {
            using var disabled = UiLayout.Disabled(_page + 1 >= PageCount);
            if (ScaledButton.Small(App.Loc("online_data.next_page"))) // 下一页
                SelectPage(_page + 1);
        });
    }

    private void DrawRows()
    {
        using var table = ImRaii.Table("##OnlineDataRows", 2, ImGuiTableFlags.RowBg | ImGuiTableFlags.BordersInnerH);
        if (!table)
            return;

        var idLabel = showStatuses ? App.Loc("online_data.status_id") : App.Loc("online_data.action_id"); // 状态 ID / 技能 ID
        var nameLabel = showStatuses ? App.Loc("online_data.status_name") : App.Loc("online_data.action_name"); // 状态名称 / 技能名称
        ImGui.TableSetupColumn(idLabel, ImGuiTableColumnFlags.WidthFixed);
        ImGui.TableSetupColumn(nameLabel, ImGuiTableColumnFlags.WidthStretch);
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

    private void ApplyFilter(int page)
    {
        var query = _filter.Trim();
        _filteredEntries = query.Length == 0
            ? _orderedEntries
            : [.. _orderedEntries.Where(entry =>
                entry.IdText.Contains(query, StringComparison.OrdinalIgnoreCase)
                || (entry.Name is not null && entry.Name.Contains(query, StringComparison.OrdinalIgnoreCase)))];
        SelectPage(page);
    }

    private void SelectPage(int page)
    {
        _page = Math.Clamp(page, 0, Math.Max(PageCount - 1, 0));
        var start = _page * PageSize;
        var count = Math.Min(PageSize, _filteredEntries.Length - start);
        _rows = new (string, string?)[count];
        for (var i = 0; i < count; i++)
        {
            var entry = _filteredEntries[start + i];
            _rows[i] = (entry.IdText, entry.Name);
        }
    }

    private static string FormatId(uint id) => id.ToString(CultureInfo.InvariantCulture);
}
