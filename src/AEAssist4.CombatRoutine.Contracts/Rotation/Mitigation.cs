namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>宿主发现的敌方AoE读条；预计命中时刻使用战斗帧的单调时钟。</summary>
public readonly record struct MitigationRequest(ulong CasterObjectId, uint EnemyActionId, long ImpactAtMs);

/// <summary>本次AoE使用的能力技与目标，动作键必须来自当前循环的目录。</summary>
public readonly record struct MitigationAction(ActionCatalogKey ActionKey, ActionTarget Target);

/// <summary>按AoE请求选择减伤能力技；返回 null 表示当前不出手。宿主可能在后续帧重新求值。</summary>
public delegate MitigationAction? MitigationCallback(ICombatFrame frame, ICallbackContext context, MitigationRequest request);
