using AEAssist4.Config;
using AEAssist4.Framework.Di;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace AEAssist4.Framework.MemApi;

// 游戏数据（技能/物品名）MemApi 适配器。
[Service(typeof(IMemApiData))]
internal sealed class MemApiData : IMemApiData
{
    // 爆发药判定用的字面量，含义来自游戏物品表结构本身：
    //   ItemAction.Data[0] == 49 表示"这是进食/吃药类动作"
    //   ItemAction.Data[1] 指向 ItemFood 行
    //   ItemAction.Data[2] ∈ {15, 30} 是用药场景
    private const uint ConsumableActionType = 49;
    private const int FoodRowIndex = 1;

    private readonly IDataManager _dataManager;
    private IReadOnlyList<PotionItemInfo>? _potionItems;

    public MemApiData(IDataManager dataManager)
    {
        _dataManager = dataManager;
    }

    public string? GetActionName(uint actionId)
    {
        if (!_dataManager.GetExcelSheet<global::Lumina.Excel.Sheets.Action>().TryGetRow(actionId, out var row))
            return null;
        return row.Name.ToString();
    }

    public string? GetStatusName(uint statusId) =>
        _dataManager.GetExcelSheet<Status>().TryGetRow(statusId, out var row) ? row.Name.ToString() : null;

    public bool? GetStatusCanDispel(uint statusId) =>
        _dataManager.GetExcelSheet<Status>().TryGetRow(statusId, out var row) ? row.CanDispel : null;

    public bool TryGetActionText(uint actionId, out string name, out string description, out string macro)
    {
        name = string.Empty;
        description = string.Empty;
        macro = string.Empty;
        if (!_dataManager.GetExcelSheet<global::Lumina.Excel.Sheets.Action>().TryGetRow(actionId, out var row))
            return false;

        name = row.Name.ToString();
        // 说明在 ActionTransient 里；查不到说明不是"没有这个技能"，名字仍然返回。
        if (_dataManager.GetExcelSheet<ActionTransient>() is { } transient && transient.TryGetRow(actionId, out var text))
        {
            description = text.Description.ToString();
            macro = text.Description.ToMacroString();
        }
        return true;
    }

    public string? GetItemName(uint itemId)
    {
        if (!_dataManager.GetExcelSheet<Item>().TryGetRow(itemId, out var row))
            return null;
        return row.Name.ToString();
    }

    // 遍历整张物品表筛出爆发药。只在设置界面用到，所以结果缓存一次——
    // 物品表在游戏运行期内不变，没必要每帧重扫几万行。
    public IReadOnlyList<PotionItemInfo> GetPotionItems() => _potionItems ??= CollectPotionItems();

    private IReadOnlyList<PotionItemInfo> CollectPotionItems()
    {
        var items = new List<PotionItemInfo>();
        var foodSheet = _dataManager.GetExcelSheet<ItemFood>();
        foreach (var item in _dataManager.GetExcelSheet<Item>())
        {
            // FilterGroup 5/6 是消耗品分类，先用它挡掉绝大部分物品，避免逐条读 ItemAction。
            if (item.FilterGroup is not (5 or 6))
                continue;
            if (!item.ItemAction.TryGetValue(out var itemAction))
                continue;
            var action = itemAction.Data;
            if (action[0] != ConsumableActionType || action[FoodRowIndex] == 0 || action[2] is not (15 or 30))
                continue;
            if (!foodSheet.TryGetRow(action[FoodRowIndex], out var food))
                continue;
            // 第二段效果必须为空：爆发药只强化一项属性，带第二项的是食物一类。
            if (food.Params[1].BaseParam.RowId != 0)
                continue;
            var statId = (byte)food.Params[0].BaseParam.RowId;
            if (!Enum.IsDefined(typeof(PotionStat), statId))
                continue;
            items.Add(new PotionItemInfo(item.RowId, item.Name.ToString(), (PotionStat)statId, item.LevelItem.RowId));
        }
        // 品级降序：当前版本的药排在最前，过气版本沉底，用户一眼就能选到该用的那瓶。
        items.Sort((left, right) => right.ItemLevel.CompareTo(left.ItemLevel));
        return items;
    }
}
