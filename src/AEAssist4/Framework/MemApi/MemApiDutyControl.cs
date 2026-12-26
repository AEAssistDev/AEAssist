using AEAssist4.Framework.Di;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Enums;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using FFXIVClientStructs.FFXIV.Client.UI;
using FFXIVClientStructs.FFXIV.Client.UI.Agent;
using FFXIVClientStructs.FFXIV.Client.UI.Misc;
using FFXIVClientStructs.FFXIV.Component.GUI;

namespace AEAssist4.Framework.MemApi;

/// <summary>
/// 副本进退本、亲信战友（AgentDawn）、剧情辅助器（AgentDawnStory）、任务搜索器（ContentsFinder）、
/// 复活确认、过场跳过、战利品掷骰与装备耐久/修理/最强装备 MemApi 适配器。
/// 所有原生 UI 与代理访问均经 FFXIVClientStructs 在本文件内封装，不扩展 IDalamudHost。
/// </summary>
[Service(typeof(IMemApiDutyControl))]
internal sealed unsafe class MemApiDutyControl(
    ICondition condition,
    IPlayerState playerState,
    IDataManager dataManager) : IMemApiDutyControl
{
    private const int EquippedRepairInventoryIndex = 7;
    private const int MaxItemCondition = 30_000;
    private const int ConditionPerPercent = 300;
    private const int ContentsFinderConfirmCommenceCallback = 8;

    // 首次排本前玩家自己的任务搜索器选项，以及本插件最近一次写入的选项。
    private readonly Dictionary<uint, int> _dutyItemLevelRequiredCache = [];
    private int _averageItemLevelCache;
    private int _averageItemLevelCacheCalls;
    private int _averageItemLevelCacheLevel;
    private uint _averageItemLevelCacheClassJob;
    private DutyQueueOptions? _userQueueOptions;
    private DutyQueueOptions _appliedQueueOptions;

    public bool TryQueueTrustDuty(uint contentFinderConditionId, ReadOnlySpan<byte> preferredMemberIds = default)
    {
        if (contentFinderConditionId == 0)
            return false;

        try
        {
            var agentModule = AgentModule.Instance();
            if (agentModule == null)
                return false;

            var agent = (AgentDawn*)agentModule->GetAgentByInternalId(AgentId.Dawn);
            if (agent == null)
                return false;

            if (!EnsureDawnAgentReady(agent))
                return false;

            var data = agent->Data;
            if (data == null)
                return false;

            var entries = data->ContentData.ContentEntries;
            var count = Math.Min((int)data->ContentData.ContentEntryCount, entries.Length);
            if (count <= 0)
                return false;

            var matchedIndex = -1;
            for (var i = 0; i < count; i++)
            {
                if (entries[i].ContentFinderConditionId == contentFinderConditionId && entries[i].IsTrustAvailable)
                {
                    matchedIndex = i;
                    break;
                }
            }

            if (matchedIndex < 0)
                return false;

            agent->SelectContentEntry((uint)matchedIndex);
            agent->SetupDefaultParty();

            if (!preferredMemberIds.IsEmpty)
                ApplyPreferredTrustMembers(agent, data, preferredMemberIds);

            agent->RegisterForDuty();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool TryQueueDutySupport(uint contentFinderConditionId)
    {
        if (contentFinderConditionId == 0)
            return false;

        try
        {
            var agentModule = AgentModule.Instance();
            if (agentModule == null)
                return false;

            var agent = (AgentDawnStory*)agentModule->GetAgentByInternalId(AgentId.DawnStory);
            if (agent == null)
                return false;

            if (!EnsureDawnStoryAgentReady(agent))
                return false;

            var data = agent->Data;
            if (data == null)
                return false;

            var entries = data->ContentData.ContentEntries;
            var count = Math.Min((int)data->ContentData.ContentEntryCount, entries.Length);
            if (count <= 0)
                return false;

            var matchedIndex = -1;
            for (var i = 0; i < count; i++)
            {
                if (entries[i].ContentFinderConditionId == contentFinderConditionId && !entries[i].IsNotYetSupported)
                {
                    matchedIndex = i;
                    break;
                }
            }

            if (matchedIndex < 0)
                return false;

            agent->SelectContentEntry((uint)matchedIndex);
            agent->SetupDefaultParty();
            agent->RegisterForDuty();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool TryQueueRegularDuty(uint contentFinderConditionId, in DutyQueueOptions options = default)
    {
        if (contentFinderConditionId == 0)
            return false;

        try
        {
            if (ContentsFinder.StaticAddressPointers.pInstance == null
                || ContentsFinderQueueInfo.MemberFunctionPointers.QueueDuties == null)
            {
                return false;
            }

            var cf = ContentsFinder.Instance();
            if (cf == null)
                return false;

            var queueInfo = cf->GetQueueInfo();
            if (queueInfo == null)
                return false;

            _userQueueOptions ??= ReadQueueOptions(cf);
            WriteQueueOptions(cf, in options);
            _appliedQueueOptions = ReadQueueOptions(cf);

            var cfcId = contentFinderConditionId;
            queueInfo->QueueDuties(&cfcId, 1);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public void RestoreQueueOptions()
    {
        if (_userQueueOptions is not { } original)
            return;

        _userQueueOptions = null;
        try
        {
            if (ContentsFinder.StaticAddressPointers.pInstance == null)
                return;

            // 玩家期间自己改过选项时，以玩家的为准。
            var cf = ContentsFinder.Instance();
            if (cf != null && ReadQueueOptions(cf) == _appliedQueueOptions)
                WriteQueueOptions(cf, in original);
        }
        catch (InvalidOperationException)
        {
        }
    }

    private static DutyQueueOptions ReadQueueOptions(ContentsFinder* cf) => new(
        cf->IsUnrestrictedParty,
        cf->IsMinimalIL,
        cf->IsSilenceEcho,
        cf->IsLevelSync,
        cf->IsExplorerMode,
        (byte)cf->LootRules);

    private static void WriteQueueOptions(ContentsFinder* cf, in DutyQueueOptions options)
    {
        cf->IsUnrestrictedParty = options.UnrestrictedParty;
        cf->IsMinimalIL = options.MinimalItemLevel;
        cf->IsSilenceEcho = options.SilenceEcho;
        cf->IsLevelSync = options.LevelSync;
        cf->IsExplorerMode = options.ExplorerMode;
        cf->LootRules = (ContentsFinder.LootRule)Math.Min(options.LootRule, (byte)ContentsFinder.LootRule.Lootmaster);
    }

    public bool TryCancelDutyQueue()
    {
        try
        {
            if (ContentsFinder.StaticAddressPointers.pInstance == null
                || ContentsFinderQueueInfo.MemberFunctionPointers.CancelQueue == null)
            {
                return false;
            }

            var cf = ContentsFinder.Instance();
            var queueInfo = cf != null ? cf->GetQueueInfo() : null;
            if (queueInfo == null)
                return false;

            queueInfo->CancelQueue();
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public DutyQueueState GetQueueState()
    {
        try
        {
            if (ContentsFinder.StaticAddressPointers.pInstance == null)
                return DutyQueueState.Idle;

            var cf = ContentsFinder.Instance();
            if (cf == null)
                return DutyQueueState.Idle;

            return cf->QueueInfo.QueueState switch
            {
                ContentsFinderQueueState.Pending or ContentsFinderQueueState.Queued => DutyQueueState.Queued,
                ContentsFinderQueueState.Ready => DutyQueueState.ConfirmReady,
                ContentsFinderQueueState.Accepted or ContentsFinderQueueState.InContent => DutyQueueState.Entering,
                _ => DutyQueueState.Idle
            };
        }
        catch (InvalidOperationException)
        {
            return DutyQueueState.Idle;
        }
    }

    public bool IsDutyConfirmOpen() => TryGetReadyAddon("ContentsFinderConfirm", out _);

    public bool TryConfirmDuty()
    {
        if (!TryGetReadyAddon("ContentsFinderConfirm", out var addon))
            return false;

        try
        {
            return addon->FireCallbackInt(ContentsFinderConfirmCommenceCallback);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool TryLeaveDuty(bool forced = false)
    {
        try
        {
            if (EventFramework.MemberFunctionPointers.LeaveCurrentContent == null)
                return false;

            if (!forced
                && EventFramework.MemberFunctionPointers.CanLeaveCurrentContent != null
                && !EventFramework.CanLeaveCurrentContent())
            {
                return false;
            }

            EventFramework.LeaveCurrentContent(forced);
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool IsRevivePromptOpen()
    {
        if (!condition[ConditionFlag.Unconscious])
            return false;

        return TryGetReviveConfirmDialog(out _) || TryGetReadyAddon("Revive", out _);
    }

    public bool TryConfirmRevive()
    {
        if (!condition[ConditionFlag.Unconscious])
            return false;

        try
        {
            if (TryGetReviveConfirmDialog(out var yesNo))
            {
                var dialog = (AddonSelectYesno*)yesNo;
                if (dialog->YesButton != null && !dialog->YesButton->IsEnabled)
                    return false;
                return yesNo->FireCallbackInt(NativeConfirmDialog.YesCallback);
            }
            if (TryGetReadyAddon("Revive", out var revive))
                return revive->FireCallbackInt(0);
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    // 仅当 SelectYesno 确实归属于 AgentRevive 时才视为复活确认框，防止误点返回入口/邀请/放弃战利品等无关对话框。
    private static bool TryGetReviveConfirmDialog(out AtkUnitBase* dialog)
    {
        dialog = null;
        try
        {
            var agentModule = AgentModule.Instance();
            var reviveAgent = agentModule != null ? agentModule->GetAgentByInternalId(AgentId.Revive) : null;
            if (reviveAgent == null || reviveAgent->AddonId == 0)
                return false;

            return NativeConfirmDialog.TryGet(reviveAgent->AddonId, out dialog);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool IsInCutscene() =>
        condition[ConditionFlag.OccupiedInCutSceneEvent]
        || condition[ConditionFlag.WatchingCutscene]
        || condition[ConditionFlag.WatchingCutscene78];

    public bool TrySkipCutscene()
    {
        if (!IsInCutscene())
            return false;

        try
        {
            if (TryGetReadyAddon("CutSceneSelectString", out var skipAddon))
                return skipAddon->FireCallbackInt(0);
            return false;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public int CopyPendingLoot(Span<PendingLootItem> destination)
    {
        if (destination.IsEmpty)
            return 0;

        try
        {
            if (Loot.StaticAddressPointers.pInstance == null)
                return 0;

            var loot = Loot.Instance();
            if (loot == null)
                return 0;

            var items = loot->Items;
            var written = 0;
            for (var i = 0; i < items.Length && written < destination.Length; i++)
            {
                ref readonly var item = ref items[i];
                if (item.ItemId == 0 || item.RollState == RollState.Unavailable)
                    continue;

                var alreadyRolled = item.RollState == RollState.Rolled || item.RollResult != RollResult.UnAwarded;
                var canNeed = !alreadyRolled && item.RollState == RollState.UpToNeed;
                var canGreed = !alreadyRolled && item.RollState is RollState.UpToNeed or RollState.UpToGreed;
                var canPass = !alreadyRolled && item.RollState is RollState.UpToNeed or RollState.UpToGreed or RollState.UpToPass;

                destination[written++] = new PendingLootItem(
                    Index: i,
                    ItemId: item.ItemId,
                    ChestObjectId: item.ChestObjectId,
                    CanNeed: canNeed,
                    CanGreed: canGreed,
                    CanPass: canPass,
                    AlreadyRolled: alreadyRolled);
            }

            return written;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    public bool TryRollLoot(int lootIndex, LootRollAction action)
    {
        if (lootIndex is < 0 or >= 16)
            return false;

        if (!TryGetReadyAddon("NeedGreed", out var addon))
            return false;

        try
        {
            if (Loot.StaticAddressPointers.pInstance == null)
                return false;

            var loot = Loot.Instance();
            if (loot == null || lootIndex >= loot->Items.Length)
                return false;

            ref readonly var item = ref loot->Items[lootIndex];
            if (item.ItemId == 0
                || item.RollState is RollState.Unavailable or RollState.Rolled
                || item.RollResult != RollResult.UnAwarded)
            {
                return false;
            }

            var eligible = action switch
            {
                LootRollAction.Need => item.RollState == RollState.UpToNeed,
                LootRollAction.Greed => item.RollState is RollState.UpToNeed or RollState.UpToGreed,
                LootRollAction.Pass => item.RollState is RollState.UpToNeed or RollState.UpToGreed or RollState.UpToPass,
                _ => false
            };
            if (!eligible)
                return false;

            var values = stackalloc AtkValue[2];
            values[0].Type = AtkValueType.Int;
            values[0].Int = (int)action;
            values[1].Type = AtkValueType.Int;
            values[1].Int = lootIndex;
            return addon->FireCallback(2, values);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public int GetDutyItemLevelRequired(uint contentFinderConditionId)
    {
        if (contentFinderConditionId == 0)
            return 0;
        if (_dutyItemLevelRequiredCache.TryGetValue(contentFinderConditionId, out var cached))
            return cached;

        // 查不到（GameData 未就绪等）不写缓存，避免把暂时的 0 记成永久无需求。
        if (dataManager.GameData?.GetExcelSheet<Lumina.Excel.Sheets.ContentFinderCondition>() is { } sheet
            && sheet.TryGetRow(contentFinderConditionId, out var row))
        {
            var required = (int)row.ItemLevelRequired;
            _dutyItemLevelRequiredCache[contentFinderConditionId] = required;
            return required;
        }

        return 0;
    }

    public int ReadAverageItemLevel()
    {
        // 选本上下文每帧都会读，缓存约 60 次调用再重算，避免逐帧查表；
        // 等级或职业变化（升级/切职业）时立即失效，避免读到旧职业/旧等级的平均装等。
        if (_averageItemLevelCache > 0
            && _averageItemLevelCacheLevel == playerState.Level
            && _averageItemLevelCacheClassJob == playerState.ClassJob.RowId
            && ++_averageItemLevelCacheCalls < 60)
            return _averageItemLevelCache;

        _averageItemLevelCacheCalls = 0;
        _averageItemLevelCacheLevel = playerState.Level;
        _averageItemLevelCacheClassJob = playerState.ClassJob.RowId;
        _averageItemLevelCache = ReadAverageItemLevelUncached();
        return _averageItemLevelCache;
    }

    private int ReadAverageItemLevelUncached()
    {
        try
        {
            if (InventoryManager.StaticAddressPointers.pInstance == null)
                return 0;

            var inventory = InventoryManager.Instance();
            if (inventory == null)
                return 0;

            var equipped = inventory->GetInventoryContainer(InventoryType.EquippedItems);
            if (equipped == null || !equipped->IsLoaded || equipped->Items == null || equipped->Size <= 0)
                return 0;

            if (dataManager.GameData?.GetExcelSheet<Lumina.Excel.Sheets.Item>() is not { } itemSheet)
                return 0;

            var scalingCap = 0;
            if (dataManager.GameData?.GetExcelSheet<Lumina.Excel.Sheets.ParamGrow>() is { } paramGrowSheet
                && paramGrowSheet.TryGetRow((uint)playerState.Level, out var paramGrow))
                scalingCap = paramGrow.ItemLevelSync;

            // 游戏平均装等口径：主手、副手、头、身、手、腿、脚、耳、颈、腕、戒指x2 共 12 个部位；
            // 无副手的职业主手计两次。腰带与灵魂水晶不计。
            ReadOnlySpan<int> slots = [0, 1, 2, 3, 4, 6, 7, 8, 9, 10, 11, 12];
            var total = 0;
            var mainHandLevel = 0;
            for (var i = 0; i < slots.Length; i++)
            {
                var slot = slots[i];
                var level = 0;
                if (slot < equipped->Size)
                {
                    var itemId = equipped->Items[slot].ItemId;
                    if (itemId != 0 && itemSheet.TryGetRow(itemId, out var row))
                    {
                        level = (int)row.LevelItem.RowId;
                        // 成长装备（预购经验耳环等）的 LevelItem 是满级值，实际装等随当前等级成长，
                        // 以 ParamGrow 当前等级的 ItemLevelSync 封顶（实测 71 级耳坠表值 560、实际 400，
                        // 算得平均装等与游戏显示一致）。
                        if (scalingCap > 0 && IsScalingItem(row))
                            level = Math.Min(level, scalingCap);
                    }
                }

                if (slot == 0)
                    mainHandLevel = level;
                else if (slot == 1 && level == 0)
                    level = mainHandLevel;

                total += level;
            }

            return total / slots.Length;
        }
        catch (InvalidOperationException)
        {
            return 0;
        }
    }

    // 成长装备（预购经验耳环等）的属性是 55/56 Main/Secondary Attribute，随等级与职业变化；
    // 普通装备是具体属性（力量/灵巧等），以此区分。
    private static bool IsScalingItem(Lumina.Excel.Sheets.Item row)
    {
        for (var i = 0; i < row.BaseParam.Count; i++)
        {
            var paramId = row.BaseParam[i].RowId;
            if (paramId is 55 or 56)
                return true;
        }

        return false;
    }

    public EquipmentDurabilitySummary ReadEquippedDurability(int thresholdPercent = 20)
    {
        var clampedThreshold = Math.Clamp(thresholdPercent, 0, 100);
        try
        {
            if (InventoryManager.StaticAddressPointers.pInstance == null)
                return default;

            var inventory = InventoryManager.Instance();
            if (inventory == null)
                return default;

            var equipped = inventory->GetInventoryContainer(InventoryType.EquippedItems);
            if (equipped == null || !equipped->IsLoaded || equipped->Items == null || equipped->Size <= 0)
                return default;

            var itemCount = 0;
            var lowestPercent = 100;
            var belowThreshold = 0;
            var hasBroken = false;

            for (var i = 0; i < equipped->Size; i++)
            {
                var item = equipped->Items[i];
                if (item.ItemId == 0)
                    continue;

                itemCount++;
                var conditionVal = Math.Clamp((int)item.Condition, 0, MaxItemCondition);
                var percent = conditionVal / ConditionPerPercent;
                if (percent < lowestPercent)
                    lowestPercent = percent;
                if (percent <= clampedThreshold)
                    belowThreshold++;
                if (conditionVal == 0)
                    hasBroken = true;
            }

            return itemCount == 0
                ? default
                : new EquipmentDurabilitySummary(itemCount, lowestPercent, belowThreshold, hasBroken);
        }
        catch (InvalidOperationException)
        {
            return default;
        }
    }

    public bool TrySelfRepairEquipped()
    {
        try
        {
            if (RepairManager.StaticAddressPointers.pInstance == null
                || RepairManager.MemberFunctionPointers.RepairAllItems == null)
            {
                return false;
            }

            var repair = RepairManager.Instance();
            return repair != null && repair->RepairAllItems(isNpc: false, inventoryIndex: EquippedRepairInventoryIndex, arg0: 0);
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    public bool TryEquipRecommendedGear()
    {
        if (!playerState.IsLoaded || playerState.ClassJob.RowId == 0)
            return false;

        try
        {
            var ui = UIModule.Instance();
            var recommend = ui != null ? ui->GetRecommendEquipModule() : null;
            if (recommend == null
                || RecommendEquipModule.MemberFunctionPointers.SetupForClassJob == null
                || RecommendEquipModule.MemberFunctionPointers.EquipRecommendedGear == null)
            {
                return false;
            }

            if (!recommend->SetupForClassJob((byte)playerState.ClassJob.RowId))
                return false;

            recommend->EquipRecommendedGear();
            // 换装后平均装等已变化，清掉缓存让下一次读取重算。
            _averageItemLevelCache = 0;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private static bool TryGetReadyAddon(string name, out AtkUnitBase* addon)
    {
        addon = null;
        try
        {
            var manager = RaptureAtkUnitManager.Instance();
            if (manager == null)
                return false;

            var candidate = manager->GetAddonByName(name);
            if (candidate == null || !candidate->IsVisible || !candidate->IsReady)
                return false;

            addon = candidate;
            return true;
        }
        catch (InvalidOperationException)
        {
            return false;
        }
    }

    private bool CanOpenDutyAgent() =>
        !condition[ConditionFlag.BetweenAreas]
        && !condition[ConditionFlag.BetweenAreas51]
        && !condition[ConditionFlag.BoundByDuty]
        && !condition[ConditionFlag.BoundByDuty56]
        && !condition[ConditionFlag.BoundByDuty95]
        && !IsInCutscene();

    private bool EnsureDawnAgentReady(AgentDawn* agent)
    {
        if (agent->VirtualTable == null)
            return false;

        if (agent->Data != null && agent->IsAgentActive() && agent->IsAddonReady())
            return true;

        if (!agent->IsAgentActive() && CanOpenDutyAgent() && agent->VirtualTable->Show != null)
            agent->Show();

        return false;
    }

    private bool EnsureDawnStoryAgentReady(AgentDawnStory* agent)
    {
        if (agent->VirtualTable == null)
            return false;

        if (agent->Data != null && agent->IsAgentActive() && agent->IsAddonReady())
            return true;

        if (!agent->IsAgentActive() && CanOpenDutyAgent() && agent->VirtualTable->Show != null)
            agent->Show();

        return false;
    }

    private static void ApplyPreferredTrustMembers(AgentDawn* agent, AgentDawn.DawnData* data, ReadOnlySpan<byte> preferredMemberIds)
    {
        if (AgentDawnInterface.DawnMemberData.MemberFunctionPointers.GetMemberCount == null
            || AgentDawnInterface.DawnMemberData.MemberFunctionPointers.GetMembers == null
            || AgentDawnInterface.DawnPartyData.MemberFunctionPointers.ClearParty == null
            || AgentDawnInterface.DawnPartyData.MemberFunctionPointers.CanAddMember == null
            || AgentDawnInterface.DawnPartyData.MemberFunctionPointers.AddMember == null
            || AgentDawnInterface.DawnPartyData.MemberFunctionPointers.IsFull == null)
        {
            return;
        }

        var selectedIdx = data->ContentData.SelectedContentEntry;
        var memberCount = data->MemberData.GetMemberCount(selectedIdx);
        var members = data->MemberData.GetMembers(selectedIdx);
        if (memberCount == 0 || members == null)
            return;

        data->PartyData.ClearParty();
        for (var i = 0; i < preferredMemberIds.Length; i++)
        {
            if (data->PartyData.IsFull())
                break;

            var wantedId = preferredMemberIds[i];
            for (byte m = 0; m < memberCount; m++)
            {
                if (members[m].MemberId != wantedId)
                    continue;
                if (data->PartyData.CanAddMember(m, &members[m]))
                    data->PartyData.AddMember(m, &members[m]);
                break;
            }
        }

        if (!data->PartyData.IsFull())
            agent->SetupDefaultParty();

        if (AgentDawn.MemberFunctionPointers.UpdateAddon != null)
            agent->UpdateAddon();
    }
}
