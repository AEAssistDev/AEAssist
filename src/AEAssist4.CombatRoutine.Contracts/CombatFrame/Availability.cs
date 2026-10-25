namespace AEAssist4.CombatRoutine.Contracts;

/// <summary>单个动作采样条目的可用性：Available=来源提供了该条目；Unavailable=该动作种类不受采样支持（条目内全部事实为空）。</summary>
public enum Availability : byte
{
    /// <summary>来源提供了该条目，字段可信任。</summary>
    Available,
    /// <summary>该动作种类不受采样支持；除 ActionKey/CanonicalId 外的全部事实为空。</summary>
    Unavailable
}
