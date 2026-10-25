namespace AEAssist4.BardAI.Trainer;

/// <summary>
/// 事件类型是**字符串常量，不是 enum**。FFLogs 会加新类型（`gaugeupdate` 就是后来加的），
/// 用 enum 会让一个没见过的事件在反序列化时炸掉整份数据——而"多了一类事件"从来不是错误。
/// 这里只登记我们已经知道含义的那些，其余用 <see cref="FflogsEvent.Type"/> 的原文比较。
/// </summary>
public static class FflogsEventType
{
    /// <summary>施法完成。</summary>
    public const string Cast = "cast";

    /// <summary>开始读条。</summary>
    public const string BeginCast = "begincast";

    /// <summary>状态被施加（带 `stack` / `duration`）。</summary>
    public const string ApplyBuff = "applybuff";

    /// <summary>状态被刷新。</summary>
    public const string RefreshBuff = "refreshbuff";

    /// <summary>状态被移除。</summary>
    public const string RemoveBuff = "removebuff";

    /// <summary>已有状态加层。</summary>
    public const string ApplyBuffStack = "applybuffstack";

    /// <summary>已有状态减层。</summary>
    public const string RemoveBuffStack = "removebuffstack";

    /// <summary>伤害（实际值）。</summary>
    public const string Damage = "damage";

    /// <summary>伤害（结算前的计算值，带期望/未减免口径）。</summary>
    public const string CalculatedDamage = "calculateddamage";

    /// <summary>开场快照：带 `auras`，是唯一能看到"那一刻身上有什么"的地方。</summary>
    public const string CombatantInfo = "combatantinfo";

    /// <summary>死亡。</summary>
    public const string Death = "death";

    /// <summary>量谱变化（`gaugeID` + `data1..4`）：诗心的希望所在，形状待实测。</summary>
    public const string GaugeUpdate = "gaugeupdate";

    /// <summary>目标可选中状态变化（带 `targetable`：0 / 1）；参考侧 KPI 的停手判据用它。</summary>
    public const string TargetabilityUpdate = "targetabilityupdate";

    /// <summary>目标身上的 debuff 被施加（参考侧两条 DoT 的区间起点）。</summary>
    public const string ApplyDebuff = "applydebuff";

    /// <summary>目标身上的 debuff 被刷新（区间继续，旧段在此关闭）。</summary>
    public const string RefreshDebuff = "refreshdebuff";

    /// <summary>目标身上的 debuff 被移除（区间提前收口；没有它时按 `duration` 到期）。</summary>
    public const string RemoveDebuff = "removedebuff";
}
