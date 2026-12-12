namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>宿主发现的伤害机制；预计命中时刻使用战斗帧的单调时钟。</summary>
/// <param name="CasterObjectId">已识别的施法者；未知时为 0。</param>
/// <param name="EnemyActionId">已识别的敌方动作 ID；未知时为 0。</param>
/// <param name="ImpactAtMs">预计命中时刻；只有标记时由宿主按反应窗口估算。</param>
public readonly record struct MitigationRequest(ulong CasterObjectId, uint EnemyActionId, long ImpactAtMs)
{
    /// <summary>识别到的伤害标记；只有读条时为 <see cref="DamageMarkerKind.None"/>。</summary>
    public DamageMarkerKind MarkerKind { get; init; }

    /// <summary>标记附着的单位；只有读条或目标未知时为 0。</summary>
    public ulong MarkerTargetObjectId { get; init; }

    /// <summary>死刑明确指向的小队成员或玩家；未识别到独立伤害目标时为 0。</summary>
    public ulong TargetObjectId { get; init; }

    /// <summary>机制伤害属性；未从副本时间轴识别时为 <see cref="TimelineDamageType.Unknown"/>。</summary>
    public TimelineDamageType DamageType { get; init; }

    /// <summary>机制威胁等级；未从副本时间轴识别时为 null。</summary>
    public TimelineEventSeverity? Severity { get; init; }

    /// <summary>是否为连续多段伤害（如多段分摊）。</summary>
    public bool IsMultiHit { get; init; }
}

/// <summary>在线特效名单识别出的伤害标记。</summary>
public enum DamageMarkerKind : byte
{
    /// <summary>未识别到标记。</summary>
    None,
    /// <summary>普通分摊。</summary>
    Stack,
    /// <summary>连续分摊。</summary>
    MultiHitStack,
    /// <summary>分散伤害。</summary>
    Spread,
    /// <summary>坦克死刑。</summary>
    TankBuster
}

/// <summary>本次减伤使用的能力技与目标，动作键必须来自当前循环的目录。</summary>
public readonly record struct MitigationAction(ActionCatalogKey ActionKey, ActionTarget Target)
{
    /// <summary>动作确认后允许宿主为同一伤害机制继续求值，例如把准备好的个人盾转换成团盾。</summary>
    public bool IsPreparation { get; init; }
}

/// <summary>按伤害机制选择减伤能力技；返回 null 表示当前不出手。宿主可能在后续帧重新求值。</summary>
public delegate MitigationAction? MitigationCallback(ICombatFrame frame, ICallbackContext context, MitigationRequest request);
