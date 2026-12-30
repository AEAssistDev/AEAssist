using Dalamud.Game.ClientState.Objects.Enums;
using FFXIVClientStructs.FFXIV.Client.Game.Event;
using NativeObject = FFXIVClientStructs.FFXIV.Client.Game.Object.GameObject;
using AEAssist4.DutyFlow;
using AEAssist4.Framework.Services;
using Dalamud.Game.ClientState.Conditions;
using Dalamud.Plugin;
using Dalamud.Plugin.Services;
using FFXIVClientStructs.FFXIV.Client.Game;
using FFXIVClientStructs.FFXIV.Client.Game.UI;
using static AEAssist4.DutyFlow.DutyFlowPortResult;

namespace AEAssist4.Framework.MemApi;

/// <summary>只在框架帧采样主背包，按任务 ID 驱动可选军团服务。</summary>
internal sealed unsafe class MemApiDutyLoop(
    IDalamudPluginInterface plugins, IPlayerState player, IObjectTable objects, ICondition conditions, IClock clock)
    : IDutyLoopPort
{
    private enum Stage { Idle, Travel, CrossSort, AutoRetainer, Inventory }
    private Stage _stage;
    private DutyLoopAction _action;
    private DutyLoopOptions _options = new();
    private ulong _owner;
    private byte _company;
    private string _id = "";
    private long _submitted;
    private long _nextPoll;
    private bool _busyObserved;
    public bool CancelOnPause => _stage is Stage.CrossSort or Stage.Inventory or Stage.Travel or Stage.AutoRetainer;
    private DutyLoopSnapshot _initial;
    private bool UnsafeState => conditions.Any(ConditionFlag.InCombat, ConditionFlag.BoundByDuty,
        ConditionFlag.BoundByDuty56, ConditionFlag.LoggingOut, ConditionFlag.BetweenAreas, ConditionFlag.BetweenAreas51);

    public bool TryRead(out DutyLoopSnapshot snapshot)
    {
        snapshot = default;
        if (!player.IsLoaded || player.ContentId == 0 || UnsafeState || InventoryManager.StaticAddressPointers.pInstance == null)
            return false;
        var inv = InventoryManager.Instance();
        var state = PlayerState.Instance();
        if (inv == null || state == null) return false;
        for (var i = 0; i < 4; ++i)
        {
            var bag = inv->GetInventoryContainer((InventoryType)i);
            if (bag == null || !bag->IsLoaded || bag->Items == null || bag->Size != 35) return false;
        }
        var gc = state->GrandCompany;
        var free = inv->GetEmptySlotsInBag();
        if (free > 140) return false;
        snapshot = gc is >= 1 and <= 3
            ? new((int)free, (int)inv->GetCompanySeals(gc), (int)inv->GetMaxCompanySeals(gc))
            : new((int)free, 0, 0);
        return true;
    }

    public bool TryCount(uint itemId, out int count)
    {
        count = 0;
        if (itemId == 0 || !TryRead(out _)) return false;
        var inv = InventoryManager.Instance();
        for (var i = 0; i < 4; i++)
        {
            var bag = inv->GetInventoryContainer((InventoryType)i);
            for (var slot = 0; slot < bag->Size; slot++)
                if (bag->Items[slot].ItemId == itemId)
                    count += bag->Items[slot].Quantity;
        }
        return true;
    }

    public bool TryReadBuffs(out bool spiritbond, out bool experience)
    {
        spiritbond = experience = false;
        if (!player.IsLoaded || UnsafeState || objects.LocalPlayer is not { } local) return false;
        foreach (var status in local.StatusList)
        {
            // 不覆盖已在生效的药效、军用指南或部队同类增益。
            spiritbond |= status.StatusId is 49 or 1083 or 361;
            experience |= status.StatusId is 1080 or 365;
        }
        return true;
    }

    public DutyFlowPortResult Start(DutyLoopAction action, DutyLoopOptions options)
    {
        if (_stage != Stage.Idle || !TryRead(out _initial))
            return Failed("Inventory services are unavailable.");
        _owner = player.ContentId;
        _company = PlayerState.Instance()->GrandCompany;
        _action = action;
        _options = options.Clone();
        _id = Guid.NewGuid().ToString("N");
        _nextPoll = 0;
        try
        {
            if (action is >= DutyLoopAction.ExtractMateria and <= DutyLoopAction.Restock)
            {
                Begin(Stage.Inventory);
                return CrossResult(InventoryCall("Begin", FormattableString.Invariant($"{_id}|{_owner}|{(int)action}")));
            }
            if (_initial.MaxSeals <= 0 || action is not (DutyLoopAction.TurnIn or DutyLoopAction.Exchange))
                return Failed("Company services are unavailable.");
            if (action == DutyLoopAction.TurnIn && PlayerState.Instance()->GetGrandCompanyRank() <= 5)
                return Failed("Grand Company rank is too low for expert delivery.");
            if (action == DutyLoopAction.Exchange && (options.ExchangeItemId == 0 || options.ExchangeAbove <= options.KeepSeals))
                return Failed("Invalid exchange item or seal reserve.");
            if (UsesCrossSort)
            {
                var ready = Cross("Check", Request());
                if (ready != "ready") return Failed($"CrossSort · {ready}");
            }
            else if (Busy("AutoRetainer.PluginState.IsBusy")) return Failed("AutoRetainer is busy.");
            if (Nearby()) return Dispatch();
            if (!options.TravelToCompany) return Failed("Move within reach of your Grand Company officer.");
            if (Busy("Lifestream.IsBusy")) return Failed("Lifestream is busy.");
            plugins.GetIpcSubscriber<string, object>("Lifestream.ExecuteCommand").InvokeAction("gc");
            Begin(Stage.Travel);
            return Waiting("Lifestream · gc");
        }
        catch (Exception e) { return Failed($"Duty IPC · {e.Message}"); }
    }

    private bool UsesCrossSort => _action == DutyLoopAction.Exchange || _options.TurnInProvider == DutyTurnInProvider.CrossSort;

    private bool Nearby()
    {
        var local = objects.LocalPlayer;
        var events = EventFramework.Instance();
        if (local == null || local.Address == 0 || events == null) return false;
        var officer = Officer(_company, _action);
        foreach (var obj in objects)
            if (obj.BaseId == officer && obj.ObjectKind == ObjectKind.EventNpc && obj.IsTargetable && obj.Address != 0 &&
                events->CheckInteractRange((NativeObject*)local.Address, (NativeObject*)obj.Address, 1, false))
                return true;
        return false;
    }

    internal static uint Officer(byte gc, DutyLoopAction action)
    {
        uint personnel = gc switch { 1 => 1002388, 2 => 1002394, 3 => 1002391, _ => 0 };
        return action == DutyLoopAction.Exchange && personnel != 0 ? personnel - 1 : personnel;
    }

    private bool Busy(string channel) => plugins.GetIpcSubscriber<bool>(channel).InvokeFunc();
    private string InventoryCall(string method, string arg) =>
        plugins.GetIpcSubscriber<string, string>("CrossSort.Duty.V2." + method).InvokeFunc(arg);

    private string Cross(string method, string arg) =>
        plugins.GetIpcSubscriber<string, string>("CrossSort.Duty.V1." + method).InvokeFunc(arg);

    private string Request() => FormattableString.Invariant(
        $"{_id}|{_owner}|{_company}|{(int)_action}|{_options.ExchangeItemId}|{_options.KeepSeals}|{_options.MaxExchangeQuantity}|{_options.ExchangeAbove}|{_options.TurnInBelowSlots}");

    private void Begin(Stage stage)
    {
        _stage = stage;
        _submitted = clock.ElapsedMs;
        _busyObserved = false;
    }

    private DutyFlowPortResult Dispatch()
    {
        _stage = Stage.Idle;
        if (!TryRead(out _initial) || PlayerState.Instance()->GrandCompany != _company || player.ContentId != _owner)
            return Failed("Character or company changed.");
        if (_action == DutyLoopAction.TurnIn ? _initial.FreeSlots >= _options.TurnInBelowSlots : _initial.Seals < _options.ExchangeAbove)
            return Failed("Inventory changed during travel.");
        if (UsesCrossSort)
        {
            Begin(Stage.CrossSort);
            return CrossResult(Cross("Begin", Request()));
        }
        if (Busy("AutoRetainer.PluginState.IsBusy")) return Failed("AutoRetainer is busy.");
        plugins.GetIpcSubscriber<object>("AutoRetainer.GC.EnqueueInitiation").InvokeAction();
        Begin(Stage.AutoRetainer);
        return Waiting("AutoRetainer · GC");
    }

    private DutyFlowPortResult CrossResult(string result)
    {
        if (result == "running") return Waiting("CrossSort · " + _action);
        if (result != "succeeded") return Failed("CrossSort · " + result);
        _stage = Stage.Idle;
        return Succeeded;
    }

    public DutyFlowPortResult Poll()
    {
        if (_stage == Stage.Idle || _owner == 0 || _owner != player.ContentId)
            return Failed("Company request is no longer active.");
        var now = clock.ElapsedMs;
        if (now < _nextPoll) return Waiting();
        _nextPoll = now + 150;
        try
        {
            if (_stage == Stage.Inventory)
                return UnsafeState ? Failed("CrossSort interrupted.") : CrossResult(InventoryCall("Poll", _id));
            if (_stage == Stage.Travel)
            {
                if (Busy("Lifestream.IsBusy")) { _busyObserved = true; return Waiting(); }
                if (UnsafeState || !player.IsLoaded || objects.LocalPlayer == null) return Waiting();
                if (Nearby()) return Dispatch();
                if (_busyObserved || now - _submitted > 8000) return Failed("Lifestream did not reach the officer.");
                return Waiting();
            }
            if (UnsafeState || !TryRead(out var current) || PlayerState.Instance()->GrandCompany != _company)
                return Failed("Company request interrupted.");
            if (_stage == Stage.CrossSort) return CrossResult(Cross("Poll", _id));
            if (Busy("AutoRetainer.PluginState.IsBusy")) { _busyObserved = true; return Waiting(); }
            if (!_busyObserved && now - _submitted < 8000) return Waiting();
            _stage = Stage.Idle;
            return _busyObserved && (current.FreeSlots > _initial.FreeSlots || current.Seals > _initial.Seals)
                ? Succeeded : Failed("AutoRetainer delivery was not confirmed.");
        }
        catch (Exception e) { return Failed($"Duty IPC · {e.Message}"); }
    }

    public void Cancel()
    {
        var previous = _stage;
        _stage = Stage.Idle;
        try
        {
            if (previous == Stage.Inventory) InventoryCall("Cancel", _id);
            if (previous == Stage.CrossSort) Cross("Cancel", _id);
            // 发送 gc 后可能立即进入切图，取消时还没有首次 Poll。
            if (previous == Stage.Travel && Busy("Lifestream.IsBusy"))
                plugins.GetIpcSubscriber<object>("Lifestream.Abort").InvokeAction();
        }
        catch (Exception) { /* 插件卸载时已无可取消的 IPC，CrossSort 无轮询即停止。 */ }
    }
}
