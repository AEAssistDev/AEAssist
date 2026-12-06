using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using Lumina.Excel.Sheets;

namespace AEAssist4.Framework.MemApi;

// 副本信息 MemApi 适配器。
[Service(typeof(IMemApiDuty))]
public sealed class MemApiDuty : IMemApiDuty
{
    private readonly ICondition _condition;
    private readonly IClientState _clientState;
    private readonly IDataManager _dataManager;
    private readonly IPartyList _partyList;
    private readonly IDutyState _dutyState;
    private uint? _cachedDutyTerritoryId;
    private ContentFinderCondition? _cachedDutyInfo;
    private uint? _cachedHighEndTerritoryId;
    private bool _cachedHighEndDuty;

    public MemApiDuty(
        ICondition condition,
        IClientState clientState,
        IDataManager dataManager,
        IPartyList partyList,
        IDutyState dutyState)
    {
        _condition = condition;
        _clientState = clientState;
        _dataManager = dataManager;
        _partyList = partyList;
        _dutyState = dutyState;
    }

    public bool IsBoundByDuty() =>
        _condition[ConditionFlag.BoundByDuty];

    // 与 Dalamud 副本服务识别的绑定条件一致，包含副本使用的其他绑定标志。
    public bool? IsDutyStarted() =>
        IsBoundByDuty() || _condition[ConditionFlag.BoundByDuty56] || _condition[ConditionFlag.BoundByDuty95]
            ? _dutyState.IsDutyStarted
            : null;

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
        var territoryId = _clientState.TerritoryType;
        if (_cachedDutyTerritoryId == territoryId)
            return _cachedDutyInfo;

        ContentFinderCondition? info = null;
        if (_dataManager.GetExcelSheet<TerritoryType>() is { } sheet
            && sheet.TryGetRow(territoryId, out var territory)
            && territory.ContentFinderCondition.IsValid)
        {
            info = territory.ContentFinderCondition.Value;
        }

        _cachedDutyTerritoryId = territoryId;
        _cachedDutyInfo = info;
        return info;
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

    // 兜底只数 `IPartyList.Length`（**不含自己**：它表示"你还有几个队员"）。
    private int PartyCountFallback()
    {
        var count = _partyList.Length;
        return count > 4 ? 8 : 4;
    }

    public unsafe byte? LevelSyncLevel()
    {
        // 这个 `gameMain == null` 分支**不可达**：`GameMain.Instance()` 取不到时直接抛
        // `InvalidOperationException`，不会返回 null（判据与死分支说明见
        // `MemApi/AGENTS.md` 的"Instance() 的两种读不到"一节）。测试覆盖不到它，但移除等于把
        // 真机的"取不到"变成解引用。
        var gameMain = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        if (gameMain == null) return null;
        var currentContentID = gameMain->CurrentContentFinderConditionId;
        if (currentContentID == 0) return null;

        return _dataManager.GetExcelSheet<ContentFinderCondition>() is { } sheet
            && sheet.TryGetRow(currentContentID, out var contentData)
            ? contentData.ClassJobLevelSync
            : null;
    }

    public unsafe uint GetCurrentTerritoryId()
    {
        // `gameMain != null` 这一半不可达，同 `LevelSyncLevel` 的说明。
        var gameMain = FFXIVClientStructs.FFXIV.Client.Game.GameMain.Instance();
        if (gameMain != null && gameMain->CurrentTerritoryTypeId != 0)
            return gameMain->CurrentTerritoryTypeId;
        // 这里本来就有一条兜底（读 `IClientState`），所以读不到 instance 的落点与"instance 说 0"完全一致。
        return _clientState.TerritoryType;
    }

    // 天气读不到时返回 0（乐观值），因为签名是不可空 byte；改签名会牵动 EncounterSnapshot.WeatherId。
    // 不能改成抛——一次天气读取失败不该带走整帧。
    // 该 `env != null` 分支不可达（`EnvManager.Instance()` 抛而不返回 null，见 MemApi/AGENTS.md 的"Instance() 的两种读不到"一节）。
    public unsafe byte GetWeatherId()
    {
        var env = FFXIVClientStructs.FFXIV.Client.Graphics.Environment.EnvManager.Instance();
        return env != null ? env->ActiveWeather : (byte)0;
    }

    public bool IsHighEndDuty()
    {
        var tid = GetCurrentTerritoryId();
        if (tid == 0) return false;
        if (_cachedHighEndTerritoryId == tid)
            return _cachedHighEndDuty;

        var isHighEnd = _dataManager.GetExcelSheet<TerritoryType>() is { } sheet
            && sheet.TryGetRow(tid, out var row)
            && row.ContentFinderCondition.IsValid
            && row.ContentFinderCondition.Value.HighEndDuty;

        _cachedHighEndTerritoryId = tid;
        _cachedHighEndDuty = isHighEnd;
        return isHighEnd;
    }

    public bool IsPvP() =>
        FFXIVClientStructs.FFXIV.Client.Game.GameMain.IsInPvPArea();

    public bool InDeepDungeon() =>
        _condition[ConditionFlag.InDeepDungeon]
        || GetCurrentTerritoryId() is 1099 or 1100 or 1101 or 1102 or 1103
            or 1104 or 1105 or 1106 or 1107 or 1108;
}
