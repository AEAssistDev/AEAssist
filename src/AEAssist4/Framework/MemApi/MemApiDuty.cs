using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace AEAssist4.Framework.MemApi;

// 副本信息 MemApi 适配器。
[Service(typeof(IMemApiDuty))]
internal sealed class MemApiDuty : IMemApiDuty
{
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IDataManager _dataManager;
    private readonly IPartyList _partyList;

    public MemApiDuty(
        ICondition condition,
        IClientState clientState,
        IDataManager dataManager,
        IPartyList partyList)
    {
        _condition = condition;
        _clientState = clientState;
        _dataManager = dataManager;
        _partyList = partyList;
    }

    public bool IsBoundByDuty() =>
        _condition[ConditionFlag.BoundByDuty];

    public bool IsOver() =>
        !IsBoundByDuty() && _clientState.TerritoryType == 0;

    public bool InBossBattle() =>
        _condition[ConditionFlag.InCombat] &&
        _condition[ConditionFlag.BoundByDuty];

    public bool InMission() =>
        _condition[ConditionFlag.BoundByDuty] ||
        _condition[ConditionFlag.OccupiedInQuestEvent];

    public ContentFinderCondition? DutyInfo()
    {
        var territory = _dataManager.GetExcelSheet<TerritoryType>()?.GetRow(_clientState.TerritoryType);
        return territory?.ContentFinderCondition.Value;
    }

    public string DutyName()
    {
        var info = DutyInfo();
        return info?.Name.ToString() ?? string.Empty;
    }

    public int DutyMembersNumber()
    {
        var info = DutyInfo();
        if (info is not { ContentMemberType.IsValid: true })
            return PartyCountFallback();

        return info.Value.ContentMemberType.Value.MembersPerParty switch
        {
            1  => 1,
            2  => 4,
            3  => 8,
            4  => 24,
            11 => 4,
            12 => 8,
            31 => 4,
            _  => PartyCountFallback(),
        };
    }

    // 兜底只数 `IPartyList.Length`（**不含自己**，见 `IPartyList.Length` 的语义：它是"你还有几个队员"）。
    // S15 之前这里还有一条 `Math.Max(_party.All.Count, _partyList.Length)`：那个 `.Count` 是
    // "能解析成对象的队员 + 自己"，所以典型形态比 `Length` 大 1。两条路径对 `> 4` 这个档位的判决
    // 在 4 人与 8 人两种真实副本形态上完全相同（3→4、7→8），差只出现在 5–7 人的预组队上
    // （旧：5 > 4 → 8；新：4 → 4），而 `DutyMembersNumber()` 今天没有调用点。
    private int PartyCountFallback()
    {
        var count = _partyList.Length;
        return count > 4 ? 8 : 4;
    }

    public unsafe byte? LevelSyncLevel()
    {
        // 这个 `gameMain == null` 分支今天**不可达**：`GameMain.Instance()` 取不到时直接抛
        // `InvalidOperationException`，不会返回 null（判据与可达化改法见
        // `MemApi/AGENTS.md` 的"哪些守卫今天是死代码"一节）。别因为测不到就删掉它。
        var gameMain = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        if (gameMain == null) return null;
        var currentContentID = gameMain->CurrentContentFinderConditionId;
        if (currentContentID == 0) return null;

        var contentData = _dataManager.GetExcelSheet<ContentFinderCondition>()?.GetRow(currentContentID);
        return contentData?.ClassJobLevelSync;
    }

    public unsafe uint GetCurrentTerritoryId()
    {
        // `gameMain != null` 这一半今天不可达，同 `LevelSyncLevel` 的说明。
        var gameMain = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        if (gameMain != null && gameMain->CurrentTerritoryTypeId != 0)
            return gameMain->CurrentTerritoryTypeId;
        // 这里本来就有一条兜底（读 `IClientState`），所以读不到 instance 的落点与"instance 说 0"完全一致。
        return _clientState.TerritoryType;
    }

    // **本任务是"只挡住解引用"，不是修好它**：签名返回 `byte`（不可空），而 0 的语义是"天气晴朗"——
    // 所以读不到时**没有保守值可取**，返回 0 是个乐观值。目标槽位 `EncounterSnapshot.WeatherId`
    // 本来就是 `byte?`（"未知"该由 null 表达），改签名不在本任务允许的范围内，所以这条信息丢失照旧。
    // 与 `MockMemApiDuty.cs:26` 今天的 `?? 0` 至少是一致的，已记进任务报告 concerns。
    // 别再顺手把它改成"读不到就抛"——那会让一次天气读取失败带走整帧。
    // 这个 `env != null` 分支今天不可达（`EnvManager.Instance()` 抛而不返回 null），同 `LevelSyncLevel`。
    public unsafe byte GetWeatherId()
    {
        var env = FFXIVClientStructs.FFXIV.Client.Graphics.Environment.EnvManager.Instance();
        return env != null ? env->ActiveWeather : (byte)0;
    }

    public bool IsHighEndDuty()
    {
        var tid = GetCurrentTerritoryId();
        if (tid == 0) return false;
        var sheet = _dataManager.GetExcelSheet<TerritoryType>();
        if (sheet == null) return false;
        var row = sheet.GetRow(tid);
        if (!row.ContentFinderCondition.IsValid) return false;
        return row.ContentFinderCondition.Value.HighEndDuty;
    }

    public bool IsPvP() =>
        FFXIVClientStructs.FFXIV.Client.Game.GameMain.IsInPvPArea();

    public bool InDeepDungeon() =>
        GetCurrentTerritoryId() is 1099 or 1100 or 1101 or 1102 or 1103
            or 1104 or 1105 or 1106 or 1107 or 1108;
}
