namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 事件类型是字符串常量而不是 enum：FFLogs 会加新类型，用 enum 会让没见过的事件炸掉整份反序列化。
/// 这里只登记已知含义的，其余用 <see cref="FflogsEvent.Type"/> 原文比较。
/// </summary>
public static class FflogsEventType
{
    public const string Cast = "cast";

    public const string BeginCast = "begincast";

    /// <summary>状态被施加（带 `stack` / `duration`）。</summary>
    public const string ApplyBuff = "applybuff";

    public const string RefreshBuff = "refreshbuff";

    public const string RemoveBuff = "removebuff";

    public const string ApplyBuffStack = "applybuffstack";

    public const string RemoveBuffStack = "removebuffstack";

    public const string Damage = "damage";

    /// <summary>伤害（结算前的计算值，带期望/未减免口径）。</summary>
    public const string CalculatedDamage = "calculateddamage";

    /// <summary>开场快照：带 `auras`，是唯一能看到"那一刻身上有什么"的地方。</summary>
    public const string CombatantInfo = "combatantinfo";

    public const string Death = "death";

    /// <summary>量谱变化（`gaugeID` + `data1..4`）：诗心的希望所在，形状待实测。</summary>
    public const string GaugeUpdate = "gaugeupdate";

    /// <summary>目标可选中状态变化（带 `targetable`：0 / 1）；参考侧 KPI 的停手判据用它。</summary>
    public const string TargetabilityUpdate = "targetabilityupdate";

    /// <summary>目标身上的 debuff 被施加（参考侧 DoT 区间起点）。</summary>
    public const string ApplyDebuff = "applydebuff";

    /// <summary>目标身上的 debuff 被刷新（旧段在此关闭）。</summary>
    public const string RefreshDebuff = "refreshdebuff";

    /// <summary>目标身上的 debuff 被移除（区间提前收口；没有它时按 `duration` 到期）。</summary>
    public const string RemoveDebuff = "removedebuff";
}
