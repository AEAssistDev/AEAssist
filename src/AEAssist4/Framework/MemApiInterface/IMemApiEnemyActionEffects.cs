namespace AEAssist4.Framework.MemApi;

/// <summary>供AoE采集使用的有界动作效果来源。</summary>
public interface IMemApiEnemyActionEffects
{
    /// <summary>是否复制动作效果；只有已验证的小队战斗帧才启用。</summary>
    bool CaptureActive { set; }

    /// <summary>启动采样；成功返回 null，接口不可用时返回原因。</summary>
    string? Start();

    /// <summary>停止采样、释放监听并清空剩余数据。</summary>
    void Stop();

    /// <summary>读取下一笔至少包含四个伤害目标的动作效果；队列为空时返回 false。</summary>
    bool TryRead(out EnemyActionEffect effect);
}

/// <summary>单次动作结算的来源、时刻和收到伤害的目标。尚未判定来源敌我。</summary>
public readonly record struct EnemyActionEffect(ulong SourceObjectId, uint ActionId, long ReceivedAtMs, ReadOnlyMemory<ulong> DamagedTargets);
