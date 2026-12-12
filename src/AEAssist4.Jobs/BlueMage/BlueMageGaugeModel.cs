using AEAssist4.CombatRoutine.Contracts;

namespace AEAssist4.Jobs.BlueMage;

/// <summary>
/// 青魔法师无游戏侧职业量谱（<see cref="JobGaugePayload.HasSlotForKind"/> 恒为 false）；
/// 本模型仅维护模拟世界内的月之笛后遗症（狂战士化的副作用）起止窗，不产出任何载荷。
/// </summary>
internal sealed class BlueMageGaugeModel : JobGaugeModel
{
    internal const byte WaningStartSlot = 0;
    internal const byte WaningEndSlot = 1;

    private int _waningStartMs;
    private int _waningEndMs;

    public override JobGaugeKind Kind => JobGaugeKind.BlueMage;

    public override void SetPayload(in JobGaugePayload payload)
    {
        // 青魔在游戏侧没有量谱分区，忽略外部载荷写入。
    }

    public override JobGaugePayload GetPayload() => default;

    public override void ResetToEmpty()
    {
        _waningStartMs = 0;
        _waningEndMs = 0;
    }

    public override void Apply(in SimulatedGaugeEffect effect) { }

    public override bool TryReadField(SimulatedGaugeFieldId field, out int value)
    {
        value = 0;
        return false;
    }

    public override bool TryReadCustomField(byte slot, out int value)
    {
        switch (slot)
        {
            case WaningStartSlot:
                value = _waningStartMs;
                return true;
            case WaningEndSlot:
                value = _waningEndMs;
                return true;
            default:
                value = 0;
                return false;
        }
    }

    public override bool TryWriteCustomField(byte slot, int value)
    {
        switch (slot)
        {
            case WaningStartSlot:
                _waningStartMs = value;
                return true;
            case WaningEndSlot:
                _waningEndMs = value;
                return true;
            default:
                return false;
        }
    }

    public override JobGaugeModel Clone() => (BlueMageGaugeModel)MemberwiseClone();
}
