namespace AEAssist4.DutyFlow;

/// <summary>装备与修理成组，军团内部保留预兑换和余额复核顺序，空格检查始终在最后。</summary>
public enum DutyMaintenanceStep : byte
{
    Equipment, ExtractMateria, OpenCoffer, Desynthesize, Restock, Supplies, Company
}

public sealed partial class DutyLoopOptions
{
    private static DutyMaintenanceStep[] DefaultOrder => Enum.GetValues<DutyMaintenanceStep>();
    public DutyLoopPhase EnabledPhases { get; set; } = DutyLoopPhase.Before | DutyLoopPhase.Between | DutyLoopPhase.After;
    public DutyLoopPhase MateriaPhases { get; set; }
    public DutyLoopPhase CofferPhases { get; set; }
    public DutyLoopPhase DesynthPhases { get; set; }
    public DutyLoopPhase RestockPhases { get; set; }
    public DutyLoopPhase PotionPhases { get; set; }
    public DutyLoopPhase ManualPhases { get; set; }
    public uint PotionItemId { get; set; } = 27960;
    public const uint BattleManual = 14948;
    public int StopLevel { get; set; }
    public int StopItemLevel { get; set; }
    public uint StopItemId { get; set; }
    public int StopItemQuantity { get; set; }
    public DutyMaintenanceStep[] BeforeOrder { get; set; } = [..DefaultOrder];
    public DutyMaintenanceStep[] BetweenOrder { get; set; } = [..DefaultOrder];
    public DutyMaintenanceStep[] AfterOrder { get; set; } = [..DefaultOrder];

    public DutyMaintenanceStep[] Order(DutyLoopPhase phase) => phase switch
    {
        DutyLoopPhase.Before => BeforeOrder,
        DutyLoopPhase.Between => BetweenOrder,
        _ => AfterOrder
    };

    private static DutyMaintenanceStep[] NormalizeOrder(DutyMaintenanceStep[]? value)
        => (value ?? []).Where(Enum.IsDefined).Concat(DefaultOrder).Distinct().ToArray();

    private void NormalizeSteps(DutyLoopPhase all)
    {
        EnabledPhases &= all;
        MateriaPhases &= all;
        CofferPhases &= all;
        DesynthPhases &= all;
        RestockPhases &= all;
        PotionPhases &= DutyLoopPhase.Before | DutyLoopPhase.Between;
        ManualPhases &= DutyLoopPhase.Before | DutyLoopPhase.Between;
        if (PotionItemId is not (7059 or 19885 or 27960))
        {
            PotionPhases = DutyLoopPhase.None;
            PotionItemId = 27960;
        }
        StopLevel = Math.Clamp(StopLevel, 0, 100);
        StopItemLevel = Math.Clamp(StopItemLevel, 0, 9999);
        StopItemQuantity = Math.Clamp(StopItemQuantity, 0, 999999);
        BeforeOrder = NormalizeOrder(BeforeOrder);
        BetweenOrder = NormalizeOrder(BetweenOrder);
        AfterOrder = NormalizeOrder(AfterOrder);
    }

    public bool Enabled(DutyLoopPhase phase) => (EnabledPhases & phase) != 0;

    public DutyLoopPhase PhasesFor(DutyMaintenanceStep step) => step switch
    {
        DutyMaintenanceStep.ExtractMateria => MateriaPhases,
        DutyMaintenanceStep.OpenCoffer => CofferPhases,
        DutyMaintenanceStep.Desynthesize => DesynthPhases,
        DutyMaintenanceStep.Restock => RestockPhases,
        DutyMaintenanceStep.Company => TurnInPhases | ExchangePhases,
        _ => DutyLoopPhase.None
    };

    /// <summary>复制顺序及普通战备。需要消耗、转移或处理物品的新增动作必须重新选择。</summary>
    public void CopyPhase(DutyLoopPhase source, DutyLoopPhase destination)
    {
        if (source == destination || source is not (DutyLoopPhase.Before or DutyLoopPhase.Between or DutyLoopPhase.After) ||
            destination is not (DutyLoopPhase.Before or DutyLoopPhase.Between or DutyLoopPhase.After)) return;
        DutyLoopPhase Copy(DutyLoopPhase phases)
            => (phases & ~destination) | ((phases & source) == 0 ? 0 : destination);
        RepairPhases = Copy(RepairPhases);
        InventoryPhases = Copy(InventoryPhases);
        EquipPhases = Copy(EquipPhases) & ~DutyLoopPhase.After;
        FoodPhases = Copy(FoodPhases) & ~DutyLoopPhase.After;
        TurnInPhases &= ~destination;
        ExchangePhases &= ~destination;
        MateriaPhases &= ~destination;
        CofferPhases &= ~destination;
        DesynthPhases &= ~destination;
        RestockPhases &= ~destination;
        PotionPhases &= ~destination;
        ManualPhases &= ~destination;
        Order(source).CopyTo(Order(destination), 0);
    }
}
