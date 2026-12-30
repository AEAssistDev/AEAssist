namespace AEAssist4.DutyFlow;

/// <summary>单次循环维护。动作提交后仅轮询，收到确认后再读快照决定下一步。</summary>
internal sealed class DutyLoopMaintenance(IDutyLoopPort? port)
{
    private enum Step : byte { Evaluate, TurnIn, Exchange, Inventory }

    private Step _step;
    private DutyLoopAction? _pending;
    private int _sealsBeforeTurnIn;
    public DutyLoopPhase Phase { get; private set; }
    public DutyLoopOptions Options { get; private set; } = new();
    public string Status { get; private set; } = string.Empty;
    public bool Enabled => Options.Enabled(Phase);
    public bool CancelOnPause => _pending.HasValue && port?.CancelOnPause == true;
    public bool TryCount(uint id, out int count)
    {
        count = 0;
        return port != null && port.TryCount(id, out count);
    }

    public DutyConsumableSnapshot WithBuffs(DutyConsumableSnapshot current)
    {
        if (port != null && port.TryReadBuffs(out var spiritbond, out var experience))
            return current with { HasSpiritbondBuff = spiritbond, HasCompanyExpBuff = experience };
        // 读不到状态时不覆盖现有增益。
        return current with { HasSpiritbondBuff = true, HasCompanyExpBuff = true };
    }

    public void Begin(DutyLoopPhase phase, DutyLoopOptions options)
    {
        Reset();
        Phase = phase;
        Options = options.Clone();
        Options.Normalize();
    }

    public void Reset()
    {
        if (_pending.HasValue)
            port?.Cancel();
        _pending = null;
        _sealsBeforeTurnIn = -1;
        _step = Step.Evaluate;
        Phase = DutyLoopPhase.None;
        Status = string.Empty;
    }

    /// <summary>重载仅允许撤销当前阶段的授权，不重置已提交的步骤，也不沿用过期的消费参数。</summary>
    public bool Restrict(DutyLoopOptions updated)
    {
        if (Phase == DutyLoopPhase.None)
            return true;

        var next = updated.Clone();
        next.Normalize();
        if (Enabled != next.Enabled(Phase) || !Options.Order(Phase).SequenceEqual(next.Order(Phase)))
            return false;
        Options.MateriaPhases &= next.MateriaPhases;
        Options.CofferPhases &= next.CofferPhases;
        Options.DesynthPhases &= next.DesynthPhases;
        Options.RestockPhases &= next.RestockPhases;
        Options.PotionPhases &= next.PotionPhases;
        Options.ManualPhases &= next.ManualPhases;
        if (Options.PotionItemId != next.PotionItemId) Options.PotionPhases = 0;
        Options.FoodPhases &= next.FoodPhases;
        Options.EquipPhases &= next.EquipPhases;
        Options.RepairPhases &= next.RepairPhases;
        Options.InventoryPhases = next.InventoryPhases;
        Options.MinimumFreeSlots = next.MinimumFreeSlots;
        Options.TimeoutSec = next.TimeoutSec;
        var travelRevoked = Options.TravelToCompany && !next.TravelToCompany;
        if (travelRevoked || (next.TurnInPhases & Phase) == 0 || next.TurnInProvider != Options.TurnInProvider
            || next.TurnInBelowSlots < Options.TurnInBelowSlots)
            Options.TurnInPhases = DutyLoopPhase.None;
        if (travelRevoked || (next.ExchangePhases & Phase) == 0 || next.ExchangeItemId != Options.ExchangeItemId
            || next.MaxExchangeQuantity < Options.MaxExchangeQuantity || next.KeepSeals > Options.KeepSeals
            || next.ExchangeAbove > Options.ExchangeAbove)
            Options.ExchangePhases = DutyLoopPhase.None;

        return _pending switch
        {
            DutyLoopAction.TurnIn => (Options.TurnInPhases & Phase) != 0,
            DutyLoopAction.Exchange => (Options.ExchangePhases & Phase) != 0,
            DutyLoopAction.ExtractMateria => (Options.MateriaPhases & Phase) != 0,
            DutyLoopAction.OpenCoffer => (Options.CofferPhases & Phase) != 0,
            DutyLoopAction.Desynthesize => (Options.DesynthPhases & Phase) != 0,
            DutyLoopAction.Restock => (Options.RestockPhases & Phase) != 0,
            _ => true
        };
    }

    public DutyFlowPortResult Tick(float elapsedSec, DutyMaintenanceStep? step)
    {
        // 选步和首次提交分属两帧。期间可能关闭动作，不能只在排入步骤时检查。
        if (step == null && (Options.InventoryPhases & Phase) == 0)
            return DutyFlowPortResult.Succeeded;
        if (!_pending.HasValue && step is { } selected && (Options.PhasesFor(selected) & Phase) == 0)
            return DutyFlowPortResult.Succeeded;
        if (port is null)
            return DutyFlowPortResult.Failed("Duty loop maintenance port is unavailable.");
        if (elapsedSec >= Options.TimeoutSec)
            return DutyFlowPortResult.Failed($"Duty loop {Phase} timed out: {Status}");
        if (step != null && step != DutyMaintenanceStep.Company)
        {
            var action = step switch
            {
                DutyMaintenanceStep.ExtractMateria => DutyLoopAction.ExtractMateria,
                DutyMaintenanceStep.OpenCoffer => DutyLoopAction.OpenCoffer,
                DutyMaintenanceStep.Desynthesize => DutyLoopAction.Desynthesize,
                DutyMaintenanceStep.Restock => DutyLoopAction.Restock,
                _ => throw new InvalidOperationException("Invalid CrossSort step.")
            };
            var polling = _pending.HasValue;
            _pending = action;
            var result = polling ? port.Poll() : port.Start(action, Options.Clone());
            Status = string.IsNullOrEmpty(result.Reason) ? $"CrossSort · {action}" : result.Reason;
            if (result.IsSucceeded) _pending = null;
            return result;
        }
        if (_pending.HasValue)
            return HandleResult(port.Poll());

        if (!port.TryRead(out var snapshot) || snapshot.FreeSlots < 0)
            return Wait("Waiting for inventory.");

        if (step == null)
            return snapshot.FreeSlots < Options.MinimumFreeSlots
                ? DutyFlowPortResult.Failed($"Insufficient inventory space: {snapshot.FreeSlots}/{Options.MinimumFreeSlots} free slots.")
                : DutyFlowPortResult.Succeeded;

        var turnIn = (Options.TurnInPhases & Phase) != 0 && snapshot.FreeSlots < Options.TurnInBelowSlots;
        var exchange = (Options.ExchangePhases & Phase) != 0;
        if ((turnIn || exchange) && (snapshot.MaxSeals <= 0 || snapshot.Seals < 0 || snapshot.Seals > snapshot.MaxSeals))
            return Wait("Waiting for company seals.");

        var full = snapshot.Seals >= snapshot.MaxSeals;
        var canExchange = exchange && snapshot.Seals >= Options.ExchangeAbove && snapshot.Seals > Options.KeepSeals;
        if (_step == Step.Evaluate)
        {
            // 先兑换留出军票空间。背包已满但仍能收军票时，优先交装腾出空格。
            const uint venture = 21072; // 探险币不占主背包格，可以先为交装腾出军票容量。
            if (turnIn && canExchange && (snapshot.FreeSlots > 0 || full || Options.ExchangeItemId == venture))
                return Start(DutyLoopAction.Exchange, Step.TurnIn);
            _step = turnIn ? Step.TurnIn : Step.Exchange;
        }
        if (_step == Step.TurnIn)
        {
            if (turnIn)
            {
                if (full)
                    return DutyFlowPortResult.Failed("Company seals are full. Cannot turn in equipment.");
                _sealsBeforeTurnIn = snapshot.Seals;
                return Start(DutyLoopAction.TurnIn, Step.Exchange);
            }
            // 预兑换后不再需要交装，不可重复消费。
            _step = Step.Inventory;
        }
        // 交装插件可能只腾出空格；没有实际增票时不得再次花费原余额。
        if (_step == Step.Exchange && canExchange && snapshot.Seals > _sealsBeforeTurnIn)
            return Start(DutyLoopAction.Exchange, Step.Inventory);

        return DutyFlowPortResult.Succeeded;
    }

    private DutyFlowPortResult Start(DutyLoopAction action, Step next)
    {
        if (action == DutyLoopAction.Exchange && Options.ExchangeItemId == 0)
            return DutyFlowPortResult.Failed("No company seal exchange item selected.");

        _step = next;
        _pending = action;
        Status = action == DutyLoopAction.Exchange ? "Exchanging company seals." : "Turning in equipment.";
        return HandleResult(port!.Start(action, Options.Clone()));
    }

    private DutyFlowPortResult HandleResult(DutyFlowPortResult result)
    {
        if (result.IsFailed)
            return result;
        if (result.IsSucceeded)
            _pending = null;
        else if (!string.IsNullOrEmpty(result.Reason))
            Status = result.Reason;
        return DutyFlowPortResult.Waiting(Status);
    }

    private DutyFlowPortResult Wait(string reason)
    {
        Status = reason;
        return DutyFlowPortResult.Waiting(reason);
    }
}
