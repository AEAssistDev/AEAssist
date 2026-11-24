namespace AEAssist4.CombatRoutine.DataPipeline.Buffs;

/// <summary>`applybuff` / `refreshbuff` / `removebuff` 的 v2 类型常量（队友 buff 相位只读这三类）。</summary>
public static class PartyBuffEventType
{
    public const string ApplyBuff = "applybuff";

    /// <summary>已生效时续期；计作一次 application，但不重开一段 run。</summary>
    public const string RefreshBuff = "refreshbuff";

    /// <summary>从目标身上移除；缺失时 run 在战斗结束时收口并标记。</summary>
    public const string RemoveBuff = "removebuff";
}
