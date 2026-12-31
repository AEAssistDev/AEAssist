using AEAssist4.Framework.MemApi;
using AEAssist4.ImGuiEx.Controls;
using AEAssist4.ImGuiEx.Primitives;
using AEAssist4.ImGuiEx.Safety;
using Dalamud.Bindings.ImGui;
using Dalamud.Interface.Utility.Raii;

namespace AEAssist4.DutyFlow;

internal sealed partial class DutyFlowModule
{
    private readonly DutyItemSearch<DutyCompanyOffer> _offerSearch = new(static item => item.Name);
    private readonly Dictionary<uint, (string Name, string Price)> _offerLabels = [];
    private DutyLoopPhaseSettings? _offerEditor;
    private string _offerQuery = "";
    private string? _offerPayload;
    private long _nextOfferRefresh;
    private DutyCompanyOffer[] _offers = [];
    private IReadOnlyList<DutyCompanyOffer> _offerMatches = [];
    private bool _resetOfferScroll;
    private Action? _drawOfferList;
    private Action<int>? _offerRow;

    private void RefreshCompanyOffers(DutyLoopPhaseSettings settings)
    {
        if (!ReferenceEquals(_offerEditor, settings))
        {
            _offerEditor = settings;
            _offerQuery = "";
            _resetOfferScroll = true;
            _nextOfferRefresh = 0;
        }
        // 切角色、军团或军衔时更新候选，不因暂时掉线或搜索无结果覆盖已选物品。
        var now = _clock.ElapsedMs;
        if (_offerPayload != null && now < _nextOfferRefresh) return;
        _nextOfferRefresh = now + 1000;
        var payload = _hasCrossSortCompany ? MemApiDutyLoop.CrossSortOffers(_pluginInterface) : "";
        if (_offerPayload == payload) return;
        _offerPayload = payload;
        _offers = DutyCompanyOffer.Parse(payload, _data.GetItemName);
        _offerLabels.Clear();
        _resetOfferScroll = true;
        foreach (var item in _offers)
            _offerLabels[item.ItemId] = (item.Name, App.Loc("dutyflow.loop.offer_price", item.Price)); // 单价
    }

    private void DrawExchangePicker(DutyLoopPhaseSettings settings)
    {
        RefreshCompanyOffers(settings);
        ImGui.AlignTextToFramePadding();
        UiText.Label(App.Loc("dutyflow.loop.item")); // 已选物品
        if (settings.ExchangeItemId != 0)
        {
            var available = _offerLabels.TryGetValue(settings.ExchangeItemId, out var label);
            var name = label.Name ?? _data.GetItemName(settings.ExchangeItemId) ??
                App.Loc("dutyflow.loop.offer_unknown"); // 无法识别已选商品
            var clear = App.Loc("dutyflow.loop.offer_clear"); // 清除选择
            InlineLoopControl(name);
            RuleItem(name, label.Price, clear, IslandButtonKind.Ghost, selected: true);
            if (IslandButton.Draw("##df-offer-clear", clear, IslandButtonKind.Ghost, UiColors.Accent()))
            {
                settings.ExchangeItemId = 0;
                _changed = true;
            }
            else if (!available && _offers.Length > 0)
                UiBanner.Warning(App.Loc("dutyflow.loop.offer_unavailable_hint")); // 已选商品当前无法兑换
        }
        else
        {
            var empty = App.Loc("dutyflow.loop.offer_empty"); // 尚未选择商品
            InlineLoopControl(empty);
            RuleNote(empty);
        }

        if (!_hasCrossSortCompany) return;
        if (_offers.Length == 0)
        {
            RuleNote(App.Loc("dutyflow.loop.offers_missing_hint")); // 当前无可用军票商品
            return;
        }
        if (IslandSearchBox.Draw("##df-offer-search", App.Loc("dutyflow.loop.offer_search"), // 商品名、拼音或首字母
                ref _offerQuery, ImGui.GetContentRegionAvail().X))
            _resetOfferScroll = true;
        if (!_offerSearch.Update(_offers, _offerQuery)) return;
        _offerMatches = string.IsNullOrWhiteSpace(_offerQuery) ? _offers : _offerSearch.Results;
        if (_offerMatches.Count == 0)
            UiText.Disabled(App.Loc("dutyflow.loop.offer_no_match")); // 无匹配商品
        else
            RuleList("##df-offers", _offerMatches.Count, 5, _drawOfferList ??= DrawOfferList, _offerRow ??= DrawCompanyOffer);
    }

    private void DrawOfferList() =>
        RuleVisibleRows(_offerMatches.Count, ref _resetOfferScroll, _offerRow!);

    private void DrawCompanyOffer(int index)
    {
        var item = _offerMatches[index];
        using var row = ImRaii.PushId((int)item.ItemId);
        var selected = _offerEditor!.ExchangeItemId == item.ItemId;
        var picked = App.Loc("dutyflow.loop.offer_picked"); // 已选
        var pick = App.Loc("dutyflow.loop.offer_pick"); // 选择
        var action = selected ? picked : pick;
        RuleItem(item.Name, _offerLabels[item.ItemId].Price, action, IslandButtonKind.Bordered,
            selected, selected ? pick : picked);
        if (IslandButton.Draw("##df-offer-pick", action, IslandButtonKind.Bordered, UiColors.Accent(),
                rowHeight: RuleRowHeight(), enabled: !selected))
        {
            _offerEditor.ExchangeItemId = item.ItemId;
            _changed = true;
        }
    }
}
