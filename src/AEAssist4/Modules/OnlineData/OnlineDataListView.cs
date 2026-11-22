using System.Globalization;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.OnlineData;

// 每份名单持有自己的搜索和翻页状态，只有快照、筛选或页码变化时才查询本地名称。
internal sealed class OnlineDataListView(Func<uint, string?> findName, bool showStatuses = false)
{
    private const int PageSize = 12;
    private IReadOnlySet<uint>? _displayedData;
    private uint[] _orderedIds = [];
    private uint[] _filteredIds = [];
    private (string Id, string? Name)[] _rows = [];
    private string _filter = string.Empty;
    private int _page;
    private int PageCount => (_filteredIds.Length + PageSize - 1) / PageSize;

    public void Draw(string id, IReadOnlySet<uint> ids)
    {
        using var scope = ImRaii.PushId(id);
        if (!ReferenceEquals(_displayedData, ids))
        {
            _displayedData = ids;
            _orderedIds = [.. ids.Order()];
            ApplyFilter(_page);
        }

        UiLayout.Divider();
        UiLayout.Row(
            () => UiLayout.Width(126, () =>
            {
                var searchLabel = showStatuses
                    ? App.Loc("online_data.search_status_id") // 搜索状态 ID
                    : App.Loc("online_data.search_id"); // 搜索技能 ID
                if (UiInput.Text(searchLabel + "##OnlineDataId", ref _filter, 10, ImGuiInputTextFlags.CharsDecimal))
                    ApplyFilter(0);
            }),
            () => UiText.Disabled(App.Loc("online_data.entry_count", _filteredIds.Length, _orderedIds.Length))); // 显示 {0} / {1} 条

        if (_filteredIds.Length == 0)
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
        _filteredIds = _filter.Length == 0
            ? _orderedIds
            : [.. _orderedIds.Where(id => FormatId(id).StartsWith(_filter, StringComparison.Ordinal))];
        SelectPage(page);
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
            _rows[i] = (FormatId(id), findName(id));
        }
    }

    private static string FormatId(uint id) => id.ToString(CultureInfo.InvariantCulture);
}
